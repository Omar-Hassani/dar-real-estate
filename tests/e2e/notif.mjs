// Notification pipeline end to end: grouping, realtime, delivery decisions (online / offline / quiet hours), the
// moderation matrix (push + email + SMS), settings and bell operations. Restores the demo data at the end.
import http from 'node:http';
import crypto, { randomUUID } from 'node:crypto';
import { ACCOUNTS, call, done, hub, login, ok, sleep, sql, sqlId } from './lib.mjs';

const CHANNEL = { 2: 'Push', 3: 'Email', 4: 'Sms' };
const STATUS = { 1: 'Pending', 2: 'Sent', 3: 'Skipped', 4: 'Failed' };
/** { Push: 'Sent', Email: 'Pending:quiet-hours until …', … } for one notification. */
const deliveries = notificationId => Object.fromEntries(
  sql(`SELECT Channel, Status, ISNULL(LastError,'') FROM NotificationDeliveries WHERE NotificationId='${notificationId}'`)
    .split('\n').filter(Boolean)
    .map(l => { const [c, s, e] = l.split('|'); return [CHANNEL[c], STATUS[s] + (e ? `:${e}` : '')]; }));

const A = await login(ACCOUNTS.owner);
const B = await login(ACCOUNTS.buyer);
const admin = await login(ACCOUNTS.admin);

// Clean slate for A.
sql(`DELETE FROM PushSubscriptions WHERE UserId='${A.id}'; DELETE FROM UserNotificationSettings WHERE UserId='${A.id}'; DELETE FROM NotificationPreferences WHERE UserId='${A.id}'`);
await call(A, 'POST', '/notifications/read-all');

const aNotif = hub(A, '/hubs/notifications'); await aNotif.conn.start();

// ---- Chat → grouped notification ----
const mine = await call(A, 'GET', '/listings/mine?status=Published&pageSize=5');
const listing = mine.json.data.items.find(l => l.status === 'Published');
const conv = (await call(B, 'POST', '/conversations', { listingId: listing.id })).json.data;
await call(A, 'POST', `/conversations/${conv.id}/read`, {});
const send = body => call(B, 'POST', `/conversations/${conv.id}/messages`, { clientMessageId: randomUUID(), body });

await send('مرحبا، هل يمكن زيارة الشقة غداً؟');
await sleep(800);
const first = aNotif.of('NotificationReceived').at(-1);
ok(first?.type === 'NewMessage' && first.title === `رسالة جديدة من ${B.name}` && first.count === 1, 'live NotificationReceived (Arabic title)', first?.title);
ok(first?.linkPath === `/dashboard/messages/${conv.id}`, 'deep link to the conversation');
ok(aNotif.of('NotificationUnreadCountChanged').at(-1)?.count >= 1, 'live unread count');

await send('وما هو السعر النهائي؟');
await sleep(800);
const merged = aNotif.of('NotificationReceived').at(-1);
ok(merged?.id === first?.id && merged.count === 2 && merged.title.includes('(2)') && merged.body === 'وما هو السعر النهائي؟', 'second message merged into the same item', merged?.title);
const list = await call(A, 'GET', '/notifications?type=NewMessage');
ok(list.json.data.items.filter(n => !n.isRead && n.data?.conversationId === conv.id).length === 1, 'one unread bell item for the conversation');
ok(deliveries(first.id).Push === 'Skipped:no-push-subscription', 'push skipped: no subscription', JSON.stringify(deliveries(first.id)));

// ---- Push only when offline (a local push service that accepts everything; push-backend.mjs checks the payload) ----
const pushed = [];
const pushService = http.createServer((req, res) => { req.resume(); req.on('end', () => { pushed.push(req.url); res.writeHead(201); res.end(); }); });
await new Promise(r => pushService.listen(9912, r));
const b64u = buf => Buffer.from(buf).toString('base64url');
const ecdh = crypto.createECDH('prime256v1'); ecdh.generateKeys();
sql(`INSERT INTO PushSubscriptions (Id, UserId, Endpoint, P256dh, Auth, CreatedAt, FailureCount) VALUES (NEWID(), '${A.id}', 'http://localhost:9912/e2e-${randomUUID()}', '${b64u(ecdh.getPublicKey())}', '${b64u(crypto.randomBytes(16))}', SYSUTCDATETIME(), 0)`);
await send('سؤال آخر وأنت متصل');
await sleep(1000);
ok(deliveries(first.id).Push === 'Skipped:online', 'push skipped while A has an open tab', JSON.stringify(deliveries(first.id)));

await aNotif.conn.stop();
await sleep(500);
await send('رسالة وأنت غير متصل');
await sleep(1200);
ok(deliveries(first.id).Push === 'Sent' && pushed.length === 1, 'push sent when A is offline', JSON.stringify(deliveries(first.id)));
ok(Number(sql(`SELECT Count FROM Notifications WHERE Id='${first.id}'`)) === 4, 'count = 4 after four messages');

// ---- Reading the conversation reads the bell item ----
await call(A, 'POST', `/conversations/${conv.id}/read`, {});
ok(sql(`SELECT IsRead FROM Notifications WHERE Id='${first.id}'`) === '1', 'conversation read → grouped notification read');
await send('رسالة بعد القراءة');
await sleep(800);
const fresh = (await call(A, 'GET', '/notifications?type=NewMessage&unreadOnly=true')).json.data.items[0];
ok(fresh && fresh.id !== first.id && fresh.count === 1, 'a new message after reading starts a new item');
await call(A, 'POST', `/conversations/${conv.id}/read`, {});

// ---- Moderation: reject → push + email + SMS (default matrix) ----
sql(`UPDATE Users SET Email='sami.e2e@example.com', NormalizedEmail='SAMI.E2E@EXAMPLE.COM' WHERE Id='${A.id}'`);
const rejected = sqlId(`SELECT Id FROM Listings WHERE ReferenceNumber=100011`);
const submit = await call(A, 'POST', `/listings/${rejected}/submit`);
ok(submit.status === 200, 'owner resubmits listing 100011', `${submit.status} ${submit.json?.message ?? ''}`);
const reject = await call(admin, 'POST', `/admin/listings/${rejected}/reject`, { reason: 'الصور غير واضحة' });
ok(reject.status === 200, 'admin rejects it', `${reject.status} ${reject.json?.message ?? ''}`);
await sleep(1800);
const rej = (await call(A, 'GET', '/notifications?type=ListingRejected')).json.data.items[0];
ok(rej?.body?.includes('الصور غير واضحة') && rej.linkPath === '/dashboard/listings', 'rejection notification stored', rej?.body);
const d1 = deliveries(rej.id);
ok(d1.Push === 'Sent' && d1.Email === 'Sent' && d1.Sms === 'Sent', 'push + email + SMS sent', JSON.stringify(d1));

// ---- Quiet hours: delayed (not chat) ----
const nowDamascus = new Date(Date.now() + 3 * 3600_000);   // Syria is UTC+3 all year
const hhmm = d => d.toISOString().slice(11, 16);
const start = hhmm(new Date(nowDamascus.getTime() - 3600_000)), end = hhmm(new Date(nowDamascus.getTime() + 3600_000));
const put = await call(A, 'PUT', '/notifications/settings', { quietHoursEnabled: true, quietHoursStart: start, quietHoursEnd: end, timeZone: 'Asia/Damascus', soundEnabled: true, weeklyDigestEnabled: false });
ok(put.status === 200 && put.json.data.quietHoursStart === start, 'quiet hours saved', `${start}-${end}`);

await call(A, 'POST', `/listings/${rejected}/submit`);
await call(admin, 'POST', `/admin/listings/${rejected}/reject`, { reason: 'يرجى إضافة صور للمطبخ' });
await sleep(1800);
const rej2 = (await call(A, 'GET', '/notifications?type=ListingRejected')).json.data.items[0];
const d2 = deliveries(rej2.id);
ok(/^Pending:quiet-hours until/.test(d2.Email ?? '') && /^Pending:quiet-hours/.test(d2.Push ?? '') && /^Pending:quiet-hours/.test(d2.Sms ?? ''),
  'during quiet hours: delayed until the end', JSON.stringify(d2));
const actualEnd = new Date((d2.Email ?? '').split('until ')[1]);
ok(Math.abs(actualEnd - (Date.now() + 3600_000)) < 120_000, 'quiet period ends at the right UTC instant', isNaN(actualEnd) ? '' : actualEnd.toISOString());

await send('رسالة أثناء ساعات الهدوء');
await sleep(1000);
const chatQuiet = (await call(A, 'GET', '/notifications?type=NewMessage&unreadOnly=true')).json.data.items[0];
ok(deliveries(chatQuiet.id).Push === 'Skipped:quiet-hours', 'chat push dropped during quiet hours', JSON.stringify(deliveries(chatQuiet.id)));
await call(A, 'POST', `/conversations/${conv.id}/read`, {});

// ---- Settings matrix ----
const settings = (await call(A, 'GET', '/notifications/settings')).json.data;
const rejRow = settings.types.find(t => t.type === 'ListingRejected');
ok(rejRow.channels.find(c => c.channel === 'Sms').enabled && rejRow.channels.find(c => c.channel === 'InApp').locked, 'matrix: defaults + locked in-app');
ok(settings.types.find(t => t.type === 'PriceDrop').channels.find(c => c.channel === 'Email').enabled === false, 'matrix: price-drop email off by default');
ok(settings.hasEmail && settings.pushDevices === 1, 'settings report email + one push device');

await call(A, 'PUT', '/notifications/settings', { preferences: [{ type: 'ListingRejected', channel: 'Sms', enabled: false }], quietHoursEnabled: false, soundEnabled: false, weeklyDigestEnabled: true });
ok(sql(`SELECT COUNT(*) FROM NotificationPreferences WHERE UserId='${A.id}'`) === '1', 'override stored as a row');
const s2 = (await call(A, 'GET', '/notifications/settings')).json.data;
ok(!s2.types.find(t => t.type === 'ListingRejected').channels.find(c => c.channel === 'Sms').enabled && !s2.soundEnabled && s2.weeklyDigestEnabled && !s2.quietHoursEnabled, 'settings read back');
await call(A, 'PUT', '/notifications/settings', { preferences: [{ type: 'ListingRejected', channel: 'Sms', enabled: true }], quietHoursEnabled: false, soundEnabled: true, weeklyDigestEnabled: false });
ok(sql(`SELECT COUNT(*) FROM NotificationPreferences WHERE UserId='${A.id}'`) === '0', 'back to default removes the row');

const bad = await call(A, 'PUT', '/notifications/settings', { quietHoursEnabled: true, quietHoursStart: '25:99', quietHoursEnd: '07:00', soundEnabled: true, weeklyDigestEnabled: false });
ok(bad.status === 400, 'invalid quiet-hours time rejected (400)', bad.json?.errors?.[0]?.message);
const badZone = await call(A, 'PUT', '/notifications/settings', { quietHoursEnabled: false, timeZone: 'Mars/Olympus', soundEnabled: true, weeklyDigestEnabled: false });
ok(badZone.status === 400, 'unknown time zone rejected (400)', String(badZone.status));

// ---- Bell operations ----
const one = (await call(A, 'GET', '/notifications?pageSize=1')).json.data.items[0];
ok((await call(A, 'POST', `/notifications/${one.id}/read`)).status === 200, 'mark one read');
ok((await call(A, 'DELETE', `/notifications/${one.id}`)).status === 200, 'delete one');
ok((await call(B, 'POST', `/notifications/${rej.id}/read`)).status === 404, 'another user’s notification → 404');
await call(A, 'POST', '/notifications/read-all');
ok((await call(A, 'GET', '/notifications/unread-count')).json.data.count === 0, 'read-all → 0 unread');

// ---- Cleanup: demo data as before ----
sql(`DELETE FROM PushSubscriptions WHERE UserId='${A.id}'; DELETE FROM UserNotificationSettings WHERE UserId='${A.id}'; DELETE FROM NotificationPreferences WHERE UserId='${A.id}'; UPDATE Users SET Email=NULL, NormalizedEmail=NULL WHERE Id='${A.id}'`);
ok(sql(`SELECT Status FROM Listings WHERE ReferenceNumber=100011`) === '3', 'listing 100011 is back to Rejected');
pushService.close();
done();
