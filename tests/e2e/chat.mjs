// Chat backend end to end with two users: REST + ChatHub + NotificationHub (safety rules, receipts, presence, images,
// archive, block, report, delete-for-me, burst limit).
import { randomUUID } from 'node:crypto';
import { ACCOUNTS, API, call, done, hub, login, ok, sleep, testPng, waitFor } from './lib.mjs';

const A = await login(ACCOUNTS.owner);   // listing owner
const B = await login(ACCOUNTS.buyer);   // interested user
console.log('A =', A.name, ' B =', B.name);

const mine = await call(A, 'GET', '/listings/mine?status=Published&pageSize=5');
const listing = mine.json.data.items.find(l => l.status === 'Published');
ok(!!listing, 'owner has a published listing', listing?.referenceNumber);

const bNotif = hub(B, '/hubs/notifications'); await bNotif.conn.start();
const aNotif = hub(A, '/hubs/notifications'); await aNotif.conn.start();
const aChat = hub(A, '/hubs/chat'); await aChat.conn.start();
const bChat = hub(B, '/hubs/chat'); await bChat.conn.start();
ok(aChat.conn.state === 'Connected' && bNotif.conn.state === 'Connected', 'hubs connect with ?access_token');

try {
  const signalR = await import('@microsoft/signalr');
  const anon = new signalR.HubConnectionBuilder().withUrl(`${API}/hubs/chat`).configureLogging(signalR.LogLevel.None).build();
  await anon.start();
  ok(false, 'anonymous hub rejected');
} catch { ok(true, 'anonymous hub rejected'); }

const own = await call(A, 'POST', '/conversations', { listingId: listing.id });
ok(own.status === 422 && own.json.errors?.[0]?.code === 'Chat.OwnListing', 'cannot chat about own listing', own.status);

// ---- Start with a first message ----
const firstClientId = randomUUID();
const start = await call(B, 'POST', '/conversations', { listingId: listing.id, body: 'مرحبا، هل الشقة متاحة؟', clientMessageId: firstClientId });
ok(start.status === 200, 'start conversation', `${start.status} ${start.json?.message ?? ''}`);
const conv = start.json.data;
ok(conv.isInitiator && conv.otherUser.id === A.id && conv.canReply, 'conversation header from B side');
ok((await call(B, 'POST', '/conversations', { listingId: listing.id })).json.data.id === conv.id, 'start again returns the same conversation');

ok(!!await waitFor(() => aChat.of('MessageReceived').some(m => m.clientMessageId === firstClientId)), 'A received the first message live');
const alert = await waitFor(() => aNotif.of('ChatUnreadCountChanged').find(u => u.alert?.conversationId === conv.id));
ok(alert?.alert?.senderName === B.name, 'A notification hub: badge + alert with the sender name', JSON.stringify(alert?.alert ?? null));

// ---- Presence, typing ----
const presenceOfA = await bChat.conn.invoke('JoinConversation', conv.id);
ok(presenceOfA.isOnline === true, 'B sees A online on join');
await aChat.conn.invoke('JoinConversation', conv.id);
await bChat.conn.invoke('Typing', conv.id, true);
ok(!!await waitFor(() => aChat.of('TypingChanged').some(t => t.userId === B.id && t.isTyping)), 'typing relayed to A');

// ---- Send over the hub: safety rules, idempotency ----
const cid = randomUUID();
const refused = await bChat.conn.invoke('SendMessage', conv.id, { clientMessageId: cid, body: 'السعر قابل للتفاوض؟ www.example.com' }).catch(e => e);
ok(refused instanceof Error && /Chat\.LinkNotAllowed/.test(refused.message), 'external link rejected with its code');
const ack = await bChat.conn.invoke('SendMessage', conv.id, { clientMessageId: cid, body: 'السعر قابل للتفاوض؟ يا عرص' });
ok(ack.clientMessageId === cid && ack.body.includes('***'), 'hub ack + profanity masked', ack.body);
ok((await bChat.conn.invoke('SendMessage', conv.id, { clientMessageId: cid, body: 'different' })).id === ack.id, 'retry with the same clientMessageId returns the same message');
const shortLink = await bChat.conn.invoke('SendMessage', conv.id, { clientMessageId: randomUUID(), body: 'see bit.ly/abc' }).catch(e => e);
ok(/Chat\.ShortLinkNotAllowed/.test(shortLink.message ?? ''), 'shortened link rejected');
const bEn = hub(B, '/hubs/chat', 'en'); await bEn.conn.start();
const tooLong = await bEn.conn.invoke('SendMessage', conv.id, { clientMessageId: randomUUID(), body: 'x'.repeat(2001) }).catch(e => e);
ok(/at most 2000 characters/.test(tooLong.message ?? ''), 'English error text on ?lang=en');
await bEn.conn.stop();
const site = await bChat.conn.invoke('SendMessage', conv.id, { clientMessageId: randomUUID(), body: 'http://localhost:4200/ar/listings/1' }).catch(e => e);
ok(!(site instanceof Error), 'own-site link allowed');

// ---- Receipts ----
await sleep(300);
const toAck = aChat.of('MessageReceived').filter(m => m.conversationId === conv.id).map(m => m.id);
await aChat.conn.invoke('MarkDelivered', toAck);
ok(!!await waitFor(() => bChat.of('MessagesDelivered').some(d => d.conversationId === conv.id)), 'B notified: delivered ✓✓');
await aChat.conn.invoke('MarkRead', conv.id, null);
ok(!!await waitFor(() => bChat.of('MessagesRead').some(r => r.readerId === A.id)), 'B notified: read');

const inboxA = await call(A, 'GET', '/conversations?limit=50');
const itemA = inboxA.json.data.items.find(c => c.id === conv.id);
ok(itemA && itemA.unreadCount === 0 && itemA.otherUser.id === B.id, 'A inbox: conversation read (unread 0)', itemA?.lastMessage?.preview);
const itemB = (await call(B, 'GET', '/conversations?limit=50')).json.data.items.find(c => c.id === conv.id);
ok(itemB?.lastMessage?.state === 'Read', 'B inbox: last message shown as Read');

// ---- Paging ----
const page = await call(B, 'GET', `/conversations/${conv.id}/messages?limit=2`);
ok(page.json.data.items.length === 2 && page.json.data.hasMoreBefore, 'messages page + hasMoreBefore');
const older = await call(B, 'GET', `/conversations/${conv.id}/messages?before=${page.json.data.items[0].id}&limit=50`);
ok(older.json.data.items.length >= 1, 'older page via before=');

// ---- Listing share, image ----
const share = await bChat.conn.invoke('SendMessage', conv.id, { clientMessageId: randomUUID(), sharedListingId: listing.id });
ok(share.type === 'ListingShare' && share.sharedListing?.id === listing.id, 'listing share card');

const form = new FormData();
form.append('file', new Blob([testPng()], { type: 'image/png' }), 'photo.png');
form.append('clientMessageId', randomUUID());
form.append('caption', 'صورة المطبخ');
const up = await fetch(`${API}/api/v1/conversations/${conv.id}/messages/image`, { method: 'POST', headers: { Authorization: `Bearer ${B.token}` }, body: form });
const upJson = await up.json();
ok(up.status === 200 && !!upJson.data?.attachment?.url, 'image message uploaded', `${up.status} ${upJson.message ?? ''}`);
if (upJson.data?.attachment) {
  const img = await fetch(API + upJson.data.attachment.url);
  ok(img.status === 200 && img.headers.get('content-type') === 'image/webp', 'signed attachment URL serves the image without a JWT');
  ok((await fetch(API + upJson.data.attachment.url.replace(/t=.{6}/, 't=AAAAAA'))).status === 403, 'tampered token rejected');
  ok((await fetch(API + upJson.data.attachment.url.split('?')[0])).status === 403, 'missing token rejected');
}

// ---- Privacy ----
const admin = await login(ACCOUNTS.admin);
ok((await call(admin, 'GET', `/conversations/${conv.id}/messages`)).status === 404, 'non-participant gets 404');

// ---- Archive ----
await call(A, 'POST', `/conversations/${conv.id}/archive`);
ok((await call(A, 'GET', '/conversations?filter=Archived&limit=50')).json.data.items.some(c => c.id === conv.id), 'archived list');
ok(!(await call(A, 'GET', '/conversations?limit=50')).json.data.items.some(c => c.id === conv.id), 'hidden from the inbox while archived');
await bChat.conn.invoke('SendMessage', conv.id, { clientMessageId: randomUUID(), body: 'هل ما زالت متاحة؟' });
ok((await call(A, 'GET', '/conversations?limit=50')).json.data.items.some(c => c.id === conv.id), 'a new message brings it back from the archive');

// ---- Block ----
await call(A, 'POST', `/users/${B.id}/block`);
const blocked = await bChat.conn.invoke('SendMessage', conv.id, { clientMessageId: randomUUID(), body: 'hi' }).catch(e => e);
ok(/Chat\.Blocked/.test(blocked.message ?? ''), 'blocked user cannot send');
ok((await call(A, 'GET', '/users/me/blocked')).json.data.some(u => u.id === B.id), 'blocked list');
ok((await call(B, 'GET', `/conversations/${conv.id}`)).json.data.canReply === false, 'B header: canReply = false');
await call(A, 'DELETE', `/users/${B.id}/block`);
ok(!((await bChat.conn.invoke('SendMessage', conv.id, { clientMessageId: randomUUID(), body: 'شكراً' }).catch(e => e)) instanceof Error), 'unblocked: can send again');

// ---- Report (409 = already reported by an earlier run) ----
const reasons = await (await fetch(`${API}/api/v1/lookups`)).json();
const reasonId = reasons.data?.reportReasons?.find(r => r.appliesToUser)?.id;
if (reasonId) {
  const rep = await call(A, 'POST', `/conversations/${conv.id}/report`, { reasonId, details: 'e2e' });
  ok(rep.status === 200 || rep.status === 409, 'report conversation', String(rep.status));
}

// ---- Delete for me ----
await call(B, 'DELETE', `/conversations/${conv.id}`);
ok(!!await waitFor(() => bChat.of('ConversationRemoved').length > 0), 'ConversationRemoved pushed to B');
ok((await call(B, 'GET', `/conversations/${conv.id}/messages`)).json.data.items.length === 0, 'B history cleared');
ok((await call(A, 'GET', `/conversations/${conv.id}/messages`)).json.data.items.length > 0, 'A keeps the history');

// ---- Burst limit (20 / 10 s) ----
let throttled = false;
for (let i = 0; i < 25 && !throttled; i++) {
  const r = await aChat.conn.invoke('SendMessage', conv.id, { clientMessageId: randomUUID(), body: `burst ${i}` }).catch(e => e);
  if (r instanceof Error && /Chat\.TooFast/.test(r.message)) throttled = true;
}
ok(throttled, 'burst limit enforced (Chat.TooFast)');

// ---- Presence: B leaves ----
await bChat.conn.stop(); await bNotif.conn.stop();
ok(!!await waitFor(() => aChat.of('PresenceChanged').some(p => p.userId === B.id && p.isOnline === false && p.lastSeenAt)), 'A sees B go offline with lastSeenAt');

await aChat.conn.stop(); await aNotif.conn.stop();
done();
