# End-to-end checks

Scripts that drive the running system the way a browser or a push service does. They complement the xUnit suites (`tests/RealEstate.UnitTests`, `tests/RealEstate.IntegrationTests`), which stay the automated gate.

## Setup

```powershell
cd tests/e2e
npm install
```

Run the scripts from **PowerShell** on Windows: Puppeteer cannot start Edge from Git Bash here.

Prerequisites:

- The API on `http://localhost:5056` (Development environment, LocalDB `RealEstate_Dev`, VAPID keys in user-secrets).
- For browser scripts, the site on `http://localhost:4200` (`ng serve`) or the production SSR build on `http://localhost:4000`. Start the SSR build with `PORT=4000 API_ORIGIN=http://localhost:5056 NG_ALLOWED_HOSTS=localhost node dist/realestate-web/server/server.mjs`.
- The demo accounts from the seed data: `0955222333` / `0944111222` (password `Passw0rd1`) and `admin@example.com`.

## Scripts

Shared helpers (API login and calls, recorded SignalR hubs, `sqlcmd`, signed-in browser sessions, a generated test image) live in `lib.mjs`. Run everything with `npm run all`, the API-only checks with `npm run protocol`, or the browser checks with `npm run ui`.

| Script | What it proves |
|---|---|
| `chat.mjs` | Chat backend with two users over REST, ChatHub and NotificationHub: anonymous hub rejected, own-listing refusal, start + idempotent start, live message + badge alert, presence and typing, link / short-link refusal, profanity masking, `clientMessageId` idempotency, English hub errors, delivered / read receipts, paging, listing share, image with a signed URL (tampered / missing token → 403), privacy, archive, block, report, delete-for-me, burst limit, offline presence with `lastSeenAt`. |
| `notif.mjs` | Notification pipeline: grouped chat notification (live, merged count), push skipped without a subscription / while online, sent when offline (local push service), read with the conversation, rejection → push + email + SMS, quiet hours delay to the right UTC instant, chat push dropped in quiet hours, preference matrix and validation, bell operations. |
| `jobs.mjs` | Hangfire: server and recurring schedules (Syria times as UTC cron), dashboard session cookie, instant and daily saved-search alerts, non-matching search ignored, price drop once, expiry reminder once, expiry, weekly email digest written to `logs/dev-mail`. |
| `chat-ui.mjs` | Messages UI with two browsers: message button on a listing, quick replies, presence turning online live, ✓ / ✓✓ receipts, typing, Enter sends, refused link with reason + delete, photo via signed URL, archive / unarchive, mobile layout, English + dark. |
| `screenshots.mjs` | Regenerates the README screenshots in `docs/screenshots` (set `BASE` if the site is not on port 4200). |
| `notif-ui.mjs` | Always-on NotificationHub in the UI: chat toast and header badge, bell badge / panel / open-and-read, notifications page filter and live arrival, mark all read, settings matrix saved, saved-search link (and 422 on an unknown city), admin jobs button opens Hangfire, mobile bell, sign-out everywhere → login with the expiry message once. |
| `push-backend.mjs` | Web Push from the API, checked against a local mock push service: VAPID ES256 token, `aes128gcm` payload decrypted with the subscriber key (RFC 8291), TTL / Topic / Urgency, 410 Gone cleanup, SSRF endpoint rejection, and a chat message delivered through the notification pipeline. |
| `push-ui.mjs` | On the production build with the service worker (port 4000): enable button → SwPush → API registration → test push → decrypted payload shown by the service worker; sign-out unsubscribes; hubs negotiate through the SSR proxy. A headless browser cannot obtain a vendor (FCM/WNS) subscription, so a stand-in `PushManager` points at the mock service. |
| `chat-offline.mjs` | Messages page during a real API outage: banner, message kept locally, automatic resend exactly once after reconnecting. Stops and restarts the API process. |
| `a11y.mjs` | axe-core WCAG 2.1 AA scan. Set `BASE`, `THEME` (`light` / `dark`), `LOGIN` (`phone:password`) and `PAGES` (comma-separated). |

Screenshots go to `tests/e2e/shots/` (ignored by git).

## Notes

- `POST /push/test` is limited to 10 per hour per user (in memory). Restart the API to reset it between many runs.
- Login is rate limited; when scripts run back to back the helpers wait for the window to pass (you will see "login rate limited, waiting …").
- `chat.mjs`, `notif.mjs`, `jobs.mjs` and `notif-ui.mjs` restore what they change (listing 100011 back to Rejected, notification settings, the owner's e-mail, e2e saved searches). `chat-ui.mjs` deletes the buyer's conversation about listing 100007 at start.
- The scripts add data to the development database (messages, notifications, push subscriptions on `http://localhost:*`). `push-ui.mjs` removes its own local subscriptions at start.
