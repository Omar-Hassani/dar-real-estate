# Step 4 — Real-time chat, notifications and background jobs (design)

Approved design. Implementation follows the order at the end; each part references the decisions here.

## Decisions

| # | Decision | Why |
|---|---|---|
| D1 | Two hubs (`/hubs/notifications`, `/hubs/chat`). The notification hub is always connected for signed-in users and also carries the chat unread counter and "new message" alerts. The chat hub connects only while the messages page is open. | Each hub is a separate WebSocket per tab. This keeps one connection for most browsing. |
| D2 | Chat images live in private storage and are served by an endpoint that checks the caller is a participant. | Conversations are private. Trade-off: no CDN caching for these images. |
| D3 | Hangfire (free edition) on SQL Server. All periodic jobs move to it, except the view counter, which buffers in memory and stays a `BackgroundService`. The dashboard at `/hangfire` opens with a 15-minute cookie scoped to that path, issued to admins by the API. | Retries, schedules and a dashboard with no extra infrastructure. Browser navigation to the dashboard can't carry the in-memory JWT, hence the scoped cookie. |
| D4 | SMS is on by default only for "listing rejected" and "verification result". | SMS costs money. Every type × channel is user-configurable. |
| D5 | Redis backplane and Redis presence tracking are enabled when `SignalR:Redis:ConnectionString` is set. Otherwise both are in memory. | Scale-out is opt-in. A single instance needs no Redis. |

## Database changes (migration `AddRealtimeChatAndNotifications`)

### Message

| Column / change | Purpose |
|---|---|
| `ClientMessageId` (unique per sender, existing rows get `NEWID()`) | Idempotent optimistic sends and retries. |
| `DeliveredAt` | ✓✓ delivered (`ReadAt` already existed for read). |
| `SharedListingId` + `MessageType.ListingShare` | Share a listing as a card in the conversation. |
| `AttachmentThumbnailUrl`, `AttachmentWidth`, `AttachmentHeight` | Stable image layout before the image loads. |
| Index `(ConversationId, CreatedAt, Id)` | Total order for cursor pagination. |
| Content check now also accepts `SharedListingId` | A listing share has no body or attachment. |

### Conversation

| Column / change | Purpose |
|---|---|
| `LastMessageId`, `LastMessageSenderId`, `LastMessageType` | Inbox shows ✓ / ✓✓ and the type of the last message without aggregating messages. |
| `Initiator/RecipientArchivedAt` | Archiving is per side. |
| `Initiator/RecipientClearedAt` | "Delete conversation" for me only. The conversation reappears on a newer message. |
| `IsBlockedByRecipient` dropped (empty) | Blocking is per user pair; see `UserBlocks`. |

### Other existing entities

| Entity | Column / change | Purpose |
|---|---|---|
| ApplicationUser | `LastSeenAt` | Updated when the user's last realtime connection closes. "Online now" itself is in memory or Redis. |
| ApplicationUser | `ShowOnlineStatus` (default true) | Privacy: hide online / last-seen status. |
| Notification | `LinkPath` | Deep link without the language prefix. |
| Notification | `GroupKey` + unique filtered index on unread rows | Merges repeated events into one unread notification. |
| Notification | `Count` | Number of events merged into the notification ("3 new messages"). |
| Notification | New `NotificationType` values: ListingExpired, VerificationUpdate, ReportUpdate, WeeklyDigest | The other requested types already existed. |
| Listing | `ExpiryReminderSentAt` | Sends the 3-day reminder once per period. Reset on approval and on renewal. |
| Favorite | `LastNotifiedPriceUsd` | No repeated price-drop alert for the same price. |
| Report | `ConversationId` | Report a conversation. |

### New tables

| Table | Key | Purpose |
|---|---|---|
| `UserBlocks` | `(BlockerId, BlockedId)` | Blocking between two users, in every conversation. |
| `NotificationPreferences` | `(UserId, Type, Channel)` | Overrides only; the default matrix lives in code. |
| `UserNotificationSettings` | `UserId` (1:1) | Quiet hours with an IANA time zone, sound, weekly digest. |
| `PushSubscriptions` | `Id`, unique `Endpoint` | Web Push (VAPID) subscription per browser or device. |
| `NotificationDeliveries` | `Id`, unique `(NotificationId, Channel)` | Per-channel delivery log: status, attempts, last error. |

New tables are plain entities (hard delete, excluded from the audit log); existing entities keep `BaseEntity`. Hangfire creates its own `hangfire` schema at startup, outside EF migrations.

## Message flow

See the sequence diagram in the approved design: optimistic send → `SendMessage` ack (✓) → `MessageReceived` on all recipient devices → `MarkDelivered` (✓✓) → `MarkRead` (✓✓ coloured).

If the recipient is offline, a grouped push is sent instead. After a reconnect the client syncs with `after=` cursors, then retries any pending sends; retries are safe because of `ClientMessageId`.

## Hubs

### ChatHub (`/hubs/chat`)

| Client → server | Returns |
|---|---|
| `SendMessage` | `MessageDto` ack |
| `MarkDelivered(ids)` | — |
| `MarkRead(conversationId, upToMessageId)` | — |
| `JoinConversation(conversationId)` | `PresenceDto` |
| `LeaveConversation(conversationId)` | — |
| `Typing(conversationId, isTyping)` | — |

| Server → client event |
|---|
| `MessageReceived` |
| `MessagesDelivered` |
| `MessagesRead` |
| `TypingChanged` |
| `PresenceChanged` |
| `ConversationUpdated` |

### NotificationHub (`/hubs/notifications`)

| Server → client event |
|---|
| `NotificationReceived` |
| `NotificationUnreadCountChanged` |
| `ChatUnreadCountChanged` |
| `SessionRevoked` |

### Hub authentication and groups

| Item | Behaviour |
|---|---|
| Authentication | JWT read from the `access_token` query string in `OnMessageReceived` (paths `/hubs/*`). |
| Multi-device | `IUserIdProvider` uses the user-id claim, so `Clients.User(id)` reaches every device and tab. |
| Group `conv:{id}` | Typing indicator. |
| Group `presence:{userId}` | Presence changes. Joining requires sharing a conversation with that user. |

## Default notification matrix

| Type | In-app | Push | Email | SMS |
|---|---|---|---|---|
| New message | ✓ | ✓ (only when offline) | | |
| Listing approved | ✓ | ✓ | ✓ | |
| Listing rejected | ✓ | ✓ | ✓ | ✓ |
| Saved-search match | ✓ | ✓ | per search frequency | |
| Price drop | ✓ | ✓ | | |
| Expiring / expired | ✓ | ✓ | ✓ | |
| Verification result | ✓ | ✓ | ✓ | ✓ |
| New review | ✓ | ✓ | | |
| Report update | ✓ | | ✓ | |

**Quiet hours:** delay push, email and SMS until the quiet period ends. Chat push is not delayed but dropped instead, because the user sees the messages on their next visit.

## Background jobs (Hangfire)

| Job | Schedule (Asia/Damascus) |
|---|---|
| Saved-search instant match | Triggered on listing approval |
| Saved-search digest | Daily 08:00 / weekly Friday 10:00 |
| Price drop (≥ 2%, configurable) | Triggered on a price decrease |
| Expiry reminder (3 days before) | Daily 09:00 |
| Expire listings | Hourly |
| Clear expired "featured" | Hourly |
| Token / OTP cleanup | Daily 03:00 |
| Weekly email digest | Friday 11:00 |
| Exchange-rate sync | Existing interval |
| Notification delivery | Queue `notifications`; chat uses queue `critical` |

**Retries:** delivery jobs retry 5 times with backoff; every error goes to Serilog and `NotificationDeliveries`. Recurring jobs don't retry, because the next run catches up.

## REST endpoints

### Conversations — `/api/v1/conversations`

| Method and path | Purpose |
|---|---|
| `GET /` | Inbox (filter, cursor) |
| `GET /unread-count` | Total unread + conversations with new messages |
| `POST /` | Start a conversation, or return the existing one |
| `GET /{id}` | Conversation details |
| `GET /{id}/messages?before=&after=&limit=` | Cursor pagination |
| `POST /{id}/messages` | REST fallback for sending |
| `POST /{id}/messages/image` | Upload and send an image |
| `GET /{id}/attachments/{file}` | Private image, participants only |
| `POST /{id}/read` | Mark as read |
| `POST` / `DELETE /{id}/archive` | Archive / unarchive |
| `DELETE /{id}` | Delete for me |
| `POST /{id}/report` | Report the conversation |

### Users

| Method and path | Purpose |
|---|---|
| `POST` / `DELETE /api/v1/users/{id}/block` | Block / unblock |
| `GET /api/v1/users/me/blocked` | Blocked users |

### Notifications and push

| Method and path | Purpose |
|---|---|
| `GET /api/v1/notifications` | Paged list, filter by type |
| `GET /api/v1/notifications/unread-count` | Unread count |
| `POST /api/v1/notifications/{id}/read` | Mark one as read |
| `POST /api/v1/notifications/read-all` | Mark all as read |
| `DELETE /api/v1/notifications/{id}` | Delete |
| `GET` / `PUT /api/v1/notifications/settings` | Matrix, quiet hours, sound, weekly digest |
| `GET /api/v1/push/vapid-public-key` | Public key for SwPush |
| `POST` / `DELETE /api/v1/push/subscriptions` | Register / remove a subscription |
| `POST /api/v1/push/test` | Test push to myself |

### Admin

| Method and path | Purpose |
|---|---|
| `POST /api/v1/admin/jobs/dashboard-session` | Issues the `/hangfire` cookie (D3) |

## Safety

| Rule | Detail |
|---|---|
| Rate limits | 20 messages / 10 s and 300 / hour per user, enforced in the hub filter and on REST. |
| Links | External-domain and shortened links are rejected; own-site links are allowed. |
| Profanity | Masked with `***`; Arabic and English word lists in configuration. |
| Limits | 2000 characters per message, 10 MB per image. |
| Blocking | Blocked pairs cannot message each other. |

## Implementation notes (parts 2–3)

| Topic | As built |
|---|---|
| Hub errors | `HubException` whose message is JSON `{"code","message"}`: same codes as REST, text in the connection's language (`?lang=` at connect, then the `lang` claim). |
| Rate limits | Enforced inside `ChatService` (shared by the hub and REST, so neither path bypasses them). In memory per instance. |
| Private images (D2) | Served by `GET /conversations/{id}/attachments/{file}?t=`. `t` is a Data Protection token bound to the file and valid for 6 hours, issued only inside participants' `MessageDto`s, so a plain `<img>` works without the JWT. Several instances must share the Data Protection key ring. |
| Starting a conversation | Requires a verified phone (same as revealing contacts). |
| Extra event | `ConversationRemoved` (ChatHub) after "delete for me", so the user's other tabs update. |
| `SessionRevoked` | Sent from `RevokeAllAsync`: ban, sign out everywhere, password reset. |
| Hub connection lifetime | `CloseOnAuthenticationExpiration`: the client reconnects with a fresh access token. |

## Implementation notes (part 4)

| Topic | As built |
|---|---|
| Transactional sending | `INotificationWriter.AddAsync` adds (or merges) the notification inside the caller's unit of work. A SaveChanges interceptor hands only rows that were really saved to the dispatcher: in-app broadcast, then scheduling. A failed business save sends nothing. |
| Standalone events | `INotificationService.NotifyAsync` (chat, jobs) uses its own scope and save, retries once on a group-merge conflict, and never throws to the caller. |
| Pipeline | Plan job → `DeliveryPolicy.Decide` (pure, unit-testable) per channel → one delivery job per channel with its own retries. Every decision is logged in `NotificationDeliveries` (`Sent` / `Skipped:reason` / `Pending:quiet-hours until …` / `Failed`). |
| Grouping | Chat uses `conversation:{id}`: one bell item per conversation while unread, retitled "N new messages from …". A merge refreshes push only (same tag, so it replaces the previous one); it never sends a second email or SMS. Reading the conversation reads the item. |
| In-app channel | Always on (it is the notification itself); the other channels are configurable per type. |
| Delayed / read | A delayed (quiet hours) or retried delivery is skipped if the user already read the notification in the app. |
| Time zone | `Asia/Damascus` is pinned to fixed UTC+3 (`TimeZones`): Syria dropped DST in 2022, but outdated OS time-zone data still applies UTC+2 in winter. |
| Email | One bilingual RTL/LTR template (`Email.*` resources). With the Logging provider, `Email:DevOutputDirectory` saves each email as .html for preview. |
| Temporary pieces | In-process job runner (replaced by Hangfire in part 5); logging Web Push sender (replaced in part 8). |

## Implementation notes (part 5)

| Topic | As built |
|---|---|
| Layering | Job logic lives in Application services (`SavedSearchAlertService`, `PriceDropAlertService`, `ListingLifecycleService`, `WeeklyDigestService`). Hangfire classes in Infrastructure only call them. |
| Queues | `critical` (chat notifications) → `notifications` → `alerts` (matching) → `default` (recurring). Workers take from the first non-empty queue. |
| Schedules | Damascus times written as UTC cron (Syria is fixed UTC+3), e.g. daily digest 08:00 → `0 5 * * *`. Registered idempotently at every startup. |
| Matching | Same `ListingFilterBuilder` as the search page, after an indexed pre-filter on the denormalized saved-search columns. One instant alert per user per listing. Instant alerts skip email; the digest carries it. |
| Price drop | Triggered only by an owner edit of a live listing (≥ `Alerts:PriceDropMinPercent`, in USD). Each favorite stores the last price it was alerted for. |
| Saved-search link | Digest links to `/search?savedSearch={id}`; the Angular search page will load that search (part 7). |
| Dashboard | `/hangfire` with a 15-minute Data Protection cookie (`dar_jobs`, HttpOnly, SameSite=Strict, path `/hangfire`) from `POST /admin/jobs/dashboard-session`. Each request re-checks that the user is an active admin. |
| Disabled mode | `Jobs:Enabled=false` (integration tests): event jobs run in process, no recurring jobs. |
| Moved off BackgroundService | Listing expiry, featured cleanup, token cleanup (now also old notifications), exchange-rate sync. The view counter stays a BackgroundService. |

## Implementation notes (part 6)

| Topic | As built |
|---|---|
| Client state | `core/chat/ChatService` (root): ChatHub connection reference-counted by the messages screens, inbox, threads, optimistic sends. |
| Sending | The bubble appears at once. The hub ack replaces it; when the socket is down the REST fallback is used with the same `clientMessageId`. A refusal (4xx / HubException code) shows the translated reason and is not retried. A connection failure is retried automatically on reconnect or when back online. |
| Reconnect | Endless back-off while signed in. On reconnect: inbox reload, `?after=` catch-up of the open thread, rejoin its groups, resend unsent messages. The access token is refreshed before each (re)connect when it is within 60 s of expiry. |
| Read receipts | Sent only while the conversation is on screen and the tab is visible; delivered receipts otherwise. |
| Routes | `/dashboard/messages` (inbox) and `/dashboard/messages/:id` share one parent component, so switching conversations keeps the connection. Phones show inbox OR thread. |
| Listing page | "Message on Dar" button (panel + mobile bar) opens or creates the conversation; an unverified phone gets a clear message. |
| Hub URL | Production: same origin, and the SSR server proxies `/hubs` including WebSocket upgrades. Development: the hubs connect straight to the API (`environment.hubBaseUrl`) because the Angular dev-server proxy forwards each upgrade twice (the API rejects the duplicate with 409 and the socket drops). |
| Found and fixed | Token refresh had its own strict limit removed from the login limit (`refresh`: 120/min per IP; shared carrier IPs). A transient refresh failure (429, offline, 5xx) no longer signs the user out, and a really expired session now shows the "session expired" message (it was silently skipped). Dark-mode badges use `--on-fav` (white on pink was 3.2:1). |

## Implementation notes (part 7)

| Topic | As built |
|---|---|
| Always-on hub | `core/notifications/NotificationCenter` (root, started by the shell) connects the NotificationHub for as long as the user is signed in. It is also what makes a user "online" site-wide. |
| Events | `NotificationReceived` → bell list + toast (not for chat). `ChatUnreadCountChanged` → header / menu badge, plus a "new message from…" toast and a WebAudio sound (setting) unless that conversation is on screen. `SessionRevoked` → refresh; if the token is gone, sign out with one "session expired" message. |
| UI | Header: messages icon (all sizes) and bell with a panel (latest 8, mark all read, links). `/dashboard/notifications` (unread / type filters, live arrivals, delete). `/dashboard/notifications/settings` (type × channel matrix with in-app locked, quiet hours with time zone, sound, weekly digest, notes when email / phone / push are missing). |
| Merge ordering | A merged notification is sorted and displayed by `UpdatedAt ?? CreatedAt` (the audit interceptor locks `CreatedAt` on updates). |
| Saved-search link | `/search?savedSearch={id}` loads the saved filters and replaces the URL with the normal search URL; visitors sign in first. |
| Jobs dashboard | Admin layout button: issues the cookie, then opens `/hangfire`, which is proxied like `/api` (dev proxy and SSR server). |
| Found and fixed | Saved search with an unknown city / governorate / type returned 500 → now 422 `SavedSearch.InvalidFilters`. Toasts start below the header and are cleared when the bell panel opens. Time fields are 24 h with Latin digits. |

## Implementation notes (part 8)

| Topic | As built |
|---|---|
| Library | `Lib.Net.Http.WebPush`: RFC 8030 / 8291 (`aes128gcm`) / 8292 (VAPID). Chosen over `WebPush` 1.0.12, which only does the older `aesgcm` draft that Safari / iOS does not accept. No BouncyCastle (built-in .NET crypto). |
| Keys | `WebPush:PublicKey` / `PrivateKey` (P-256, base64url). Development: user-secrets. Production: a secret store. Without keys push reports "unavailable" and a logging sender is used. |
| Payload | Angular service-worker format: `notification` with title, body, icon, `lang`/`dir`, `tag` + `renotify`, and `data.onActionClick.default = navigateLastFocusedOrOpen` to the relative page URL. TTL 24 h, `Urgency: high` for chat (normal = header omitted, the RFC default), `Topic` = hash of the group tag so a pending older message of the same group is replaced at the push service. |
| Responses | 404/410 (and 400/403: foreign or malformed subscription) → subscription deleted; other errors → retried by the job queue; 5 consecutive failures → deleted. |
| SSRF guard | The server POSTs to a browser-supplied URL, so only push-service hosts are accepted (FCM, Mozilla, WNS, Apple; exact host or subdomain, https). Development adds `AdditionalEndpointHosts` / `AllowInsecureEndpoints` for a local mock push service — never in production. |
| Endpoints | `GET /push/vapid-public-key` (anonymous), `POST` / `DELETE /push/subscriptions` (one row per endpoint, re-bound to whoever signs in on that browser, max 20 per user), `POST /push/test` (own limit: 10/hour). |
| Client | `core/notifications/PushService` (SwPush). States: unsupported, server-off, ios-install (iPhone / iPad need the home-screen app), denied (with how to undo it), off, on. Settings page section with enable / test / disable. Signing out unsubscribes the browser (shared devices). |
| Service worker | `navigationUrls` exclude `/hubs` and `/hangfire` (otherwise the installed service worker answers `/hangfire` with the Angular shell). |
| Found and fixed | `Newtonsoft.Json` resolved to 11.0.1 (High advisory GHSA-5crp-9r3c-p9vr) through Hangfire since part 5 → pinned 13.0.3; `dotnet list package --vulnerable` is clean. |
| Verification | `tests/e2e/push-backend.mjs`: local mock push service decrypts the payload (RFC 8291), checks VAPID ES256, headers, 410 cleanup, SSRF rejection, delivery through the notification pipeline. `tests/e2e/push-ui.mjs`: production build with the service worker. A headless browser cannot get a vendor subscription, so a stand-in `PushManager` points at the mock service; the server-encrypted bytes are then delivered to the service worker via DevTools and shown. |

## Tests (part 9)

| Suite | Covers |
|---|---|
| `UnitTests/Notifications/DeliveryPolicyTests` | Default matrix, user overrides, excluded channels, merge = push only, inactive account, missing contact, quiet hours (delay vs chat drop), `QuietHours` across midnight, Damascus fixed UTC+3, other zones, invalid zone fallback. |
| `UnitTests/Notifications/NotificationServiceTests` | Writer: both languages with per-language arguments, merge while unread (grouped title, latest body, `IsMerge`), merge inside one unit of work, read items never reopened, groups per user, outbox only hands over saved rows. Delivery: plan + log per channel, skip reasons, quiet-hours delay to the exact UTC end, excluded channel leaves no row, email in the user's language with the link, chat push skipped when online, push payload (tag, language, URL), 410 cleanup, transient failure recorded and rethrown, read-meanwhile not sent. |
| `UnitTests/Alerts/SavedSearchAlertTests` | Instant match (email excluded, group key, link, `LastNotifiedAt`), JSON-only filters decide (price, area, rooms, neighborhood, SYP range), indexed pre-filter, live SYP rate, owner / disabled / non-instant searches, one notification per user, unpublished listing ignored; daily digest count and link, window restart without results, not-due searches untouched, weekly vs daily, owner's own listings excluded. |
| `IntegrationTests/ChatHubTests` | Real host on SQL Server, WebSockets, JWT in `?access_token=`: auth required; presence, typing, send ack + live delivery, NotificationHub badge + alert, idempotent retry, delivered / read receipts, stored state; error codes with text in the connection's language; strangers get `Error.NotFound`; block / unblock; REST fallback and hub share idempotency; inbox unread + preview. |

Mutation checks: breaking the merge rule, ignoring the saved filters, or removing the hub filter's per-invocation culture was each run against the suites. The first two were caught. The third was not: the connect request's culture already flows into the WebSocket connection, so that line is a defensive duplicate.

All integration tests share one API host (`ApiCollection`): the host is configured through process-wide environment variables, and Serilog's bootstrap logger can be frozen only once per process.

## Code review after Step 4

An independent review of every Step 4 file reported 10 findings. Each was checked against the code; 9 were fixed:

| # | Problem | Fix |
|---|---|---|
| 1 | Simultaneous start with a first message: the rejected `Conversation` insert stayed tracked, so sending the first message failed (409). | The rejected entity is removed from tracking. Same for a rejected duplicate `Message`. |
| 2 | A sender closing the tab right after the commit cancelled the conversation summary update: the message was stored but the conversation could stay out of both inboxes. A stored image could also lose its files. | Everything after the commit runs with `CancellationToken.None`. Image files are deleted only when the insert failed or a concurrent duplicate made them unused. |
| 3 | Unread counter race: "read" counted and wrote in two statements while "send" did +1. | Both paths recompute the counter from the messages in a single `UPDATE` (respecting "deleted for me"), so it converges to the truth. |
| 4 | Several merges of a grouped notification during quiet hours scheduled several pushes at the end of the period. | A merge does not schedule another delivery while one is pending; the pending job sends the latest merged state. |
| 5 | A push-service timeout (`TaskCanceledException`) escaped the device loop: no results saved, and the retry pushed again to devices already reached. | Treated as a failed device; the loop continues and results are saved. |
| 6 | "Listing expired" was sent for a listing renewed in the same moment. | Only listings the `UPDATE` actually expired are notified. |
| 7 | Inbox: a slower older response (filter / search) could overwrite the current one. | The previous request is cancelled when a new one starts. |
| 8 | Switching accounts in another tab (refresh A → B) left A's chats and bell state visible. | Chat state and both hubs reset and restart when the user id changes. |
| 9 | A re-run of the plan job re-sent channels already sent. | Rows already `Sent` are skipped unless the event is a merge. |
| 10 | Cursor pagination can skip conversations with an identical `LastMessageAt`. | Not fixed (known limitation): a composite (time, id) cursor needs a Guid comparison EF does not translate; equal timestamps to 100 ns are practically impossible. |

Regression tests: three plan-job tests (re-run, merges while pending, merge after sent) and an integration test for the double-click start. That test checks the outcome (one conversation, one message, correct counter) but does not reliably reproduce the race; fix 1 is verified by reasoning.

## Implementation order

1. Database + migration ✅
2. SignalR: authentication, ChatHub, NotificationHub ✅
3. Chat API and services ✅
4. NotificationService and channels ✅
5. Hangfire and background jobs ✅
6. Angular: ChatService and messages page ✅
7. Angular: notifications, bell, settings ✅
8. Web Push end to end ✅
9. Tests: saved-search matching and notification service (unit), ChatHub (integration) ✅
