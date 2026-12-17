// Web Push backend end-to-end against a local mock push service: VAPID (RFC 8292), aes128gcm decryption (RFC 8291),
// Topic / Urgency / TTL (RFC 8030), 410 Gone cleanup, endpoint allowlist (SSRF), delivery through the notification pipeline.
import http from 'node:http';
import crypto from 'node:crypto';
import { randomUUID } from 'node:crypto';

const API = 'http://localhost:5056/api/v1';
const PORT = 9911;
let failures = 0;
const ok = (cond, label, extra = '') => { console.log(`${cond ? 'PASS' : 'FAIL'}  ${label} ${extra}`); if (!cond) failures++; };
const sleep = ms => new Promise(r => setTimeout(r, ms));
const b64u = buf => Buffer.from(buf).toString('base64').replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
const unb64u = s => Buffer.from(s.replace(/-/g, '+').replace(/_/g, '/'), 'base64');

// ---- The "browser": a P-256 key pair and an auth secret per subscription ----
function subscriber() {
  const ecdh = crypto.createECDH('prime256v1');
  ecdh.generateKeys();
  return { ecdh, auth: crypto.randomBytes(16) };
}

const hmac = (key, data) => crypto.createHmac('sha256', key).update(data).digest();

/** RFC 8291 decryption of an aes128gcm body (RFC 8188 header: salt | rs | idlen | keyid=as_public). */
function decrypt(body, sub) {
  const salt = body.subarray(0, 16);
  const idlen = body[20];
  const asPublic = body.subarray(21, 21 + idlen);
  const ciphertext = body.subarray(21 + idlen);
  const uaPublic = sub.ecdh.getPublicKey();
  const shared = sub.ecdh.computeSecret(asPublic);

  const prkKey = hmac(sub.auth, shared);
  const keyInfo = Buffer.concat([Buffer.from('WebPush: info\0'), uaPublic, asPublic]);
  const ikm = hmac(prkKey, Buffer.concat([keyInfo, Buffer.from([1])]));
  const prk = hmac(salt, ikm);
  const cek = hmac(prk, Buffer.concat([Buffer.from('Content-Encoding: aes128gcm\0'), Buffer.from([1])])).subarray(0, 16);
  const nonce = hmac(prk, Buffer.concat([Buffer.from('Content-Encoding: nonce\0'), Buffer.from([1])])).subarray(0, 12);

  const decipher = crypto.createDecipheriv('aes-128-gcm', cek, nonce);
  decipher.setAuthTag(ciphertext.subarray(ciphertext.length - 16));
  const padded = Buffer.concat([decipher.update(ciphertext.subarray(0, ciphertext.length - 16)), decipher.final()]);
  const end = padded.lastIndexOf(2); // last record: content, 0x02 delimiter, zero padding
  return JSON.parse(padded.subarray(0, end).toString('utf8'));
}

// ---- Mock push service ----
const subs = new Map();        // path -> subscriber
const received = [];           // { path, headers, payload }
const server = http.createServer((req, res) => {
  const chunks = [];
  req.on('data', c => chunks.push(c));
  req.on('end', () => {
    const path = req.url;
    if (path.startsWith('/gone/')) { res.writeHead(410); res.end(); return; }
    const sub = subs.get(path);
    let payload = null, error = null;
    try { payload = decrypt(Buffer.concat(chunks), sub); } catch (e) { error = e.message; }
    received.push({ path, headers: req.headers, payload, error });
    res.writeHead(201); res.end();
  });
});
await new Promise(r => server.listen(PORT, r));

// ---- Helpers ----
async function login(identifier, password) {
  const r = await fetch(`${API}/auth/login`, { method: 'POST', headers: { 'Content-Type': 'application/json', 'Accept-Language': 'ar' }, body: JSON.stringify({ identifier, password }) });
  const j = await r.json();
  return { token: j.data.accessToken, id: j.data.user.id };
}
const call = async (user, method, p, body) => {
  const r = await fetch(`${API}${p}`, { method, headers: { Authorization: `Bearer ${user.token}`, 'Content-Type': 'application/json', 'Accept-Language': 'ar' }, body: body ? JSON.stringify(body) : undefined });
  const t = await r.text();
  return { status: r.status, json: t ? JSON.parse(t) : null };
};
const register = (user, path, sub) => {
  subs.set(path, sub);
  return call(user, 'POST', '/push/subscriptions', {
    endpoint: `http://localhost:${PORT}${path}`,
    keys: { p256dh: b64u(sub.ecdh.getPublicKey()), auth: b64u(sub.auth) },
    userAgent: 'e2e-mock'
  });
};
const waitFor = async (fn, ms = 20000) => { const end = Date.now() + ms; while (Date.now() < end) { const v = fn(); if (v) return v; await sleep(300); } return null; };

const A = await login('0955222333', 'Passw0rd1');
const B = await login('0944111222', 'Passw0rd1');

// ---- Config ----
const config = (await (await fetch(`${API}/push/vapid-public-key`)).json()).data;
ok(config.enabled && unb64u(config.publicKey).length === 65, 'VAPID public key published (65-byte P-256)');

// ---- Endpoint allowlist (no SSRF) ----
const s1 = subscriber();
const bad1 = await call(A, 'POST', '/push/subscriptions', { endpoint: 'http://169.254.169.254/latest/meta-data', keys: { p256dh: b64u(s1.ecdh.getPublicKey()), auth: b64u(s1.auth) } });
const bad2 = await call(A, 'POST', '/push/subscriptions', { endpoint: 'https://fcm.googleapis.com.evil.example/x', keys: { p256dh: b64u(s1.ecdh.getPublicKey()), auth: b64u(s1.auth) } });
const bad3 = await call(A, 'POST', '/push/subscriptions', { endpoint: 'https://fcm.googleapis.com/fcm/send/x', keys: { p256dh: 'short', auth: b64u(s1.auth) } });
ok(bad1.status === 422 && bad1.json.errors?.[0]?.code === 'Push.InvalidEndpoint', 'internal address rejected', String(bad1.status));
ok(bad2.status === 422, 'look-alike host rejected', String(bad2.status));
ok(bad3.status === 400, 'malformed key rejected', String(bad3.status));

// ---- Test push: headers, VAPID JWT, decryption ----
const path1 = `/ep/${randomUUID()}`;
ok((await register(A, path1, s1)).status === 200, 'subscription registered');
const test = await call(A, 'POST', '/push/test');
ok(test.status === 200 && test.json.data.sent >= 1, 'test push request', JSON.stringify(test.json?.data));
const msg = await waitFor(() => received.find(r => r.path === path1));
ok(!!msg && !msg.error, 'payload decrypted with the subscriber key (aes128gcm)', msg?.error ?? '');
const h = msg?.headers ?? {};
ok(h['content-encoding'] === 'aes128gcm' && h['ttl'] === '86400', 'Content-Encoding aes128gcm, TTL 24 h', `${h['content-encoding']} ${h['ttl']}`);
const auth = h['authorization'] ?? '';
const [, jwt, k] = auth.match(/^vapid t=([^,]+),\s*k=(.+)$/) ?? [];
const claims = jwt ? JSON.parse(unb64u(jwt.split('.')[1]).toString()) : {};
ok(k === config.publicKey && claims.aud === 'http://localhost' /* library omits the port; real push services use 443 */ && claims.sub?.startsWith('mailto:') && claims.exp > Date.now() / 1000,
  'VAPID: k = public key, aud = push origin, sub, exp', JSON.stringify(claims));
// Verify the ES256 signature with the published public key.
if (jwt) {
  const [hd, pl, sig] = jwt.split('.');
  const pub = crypto.createPublicKey({ key: { kty: 'EC', crv: 'P-256', x: b64u(unb64u(k).subarray(1, 33)), y: b64u(unb64u(k).subarray(33)) }, format: 'jwk' });
  ok(crypto.verify('sha256', Buffer.from(`${hd}.${pl}`), { key: pub, dsaEncoding: 'ieee-p1363' }, unb64u(sig)), 'VAPID JWT signature valid (ES256)');
}
const n = msg?.payload?.notification ?? {};
ok(n.title === 'الإشعارات تعمل' && n.dir === 'rtl' && n.lang === 'ar' && n.icon === '/icons/icon-192.png', 'Angular payload: title, rtl, lang, icon', n.title);
ok(n.data?.onActionClick?.default?.operation === 'navigateLastFocusedOrOpen' && n.data.onActionClick.default.url === '/ar/dashboard/notifications/settings',
  'click opens the settings page (relative URL)', n.data?.onActionClick?.default?.url);
ok(!!h['topic'] && h['topic'].length <= 32 && (h['urgency'] ?? 'normal') === 'normal', 'Topic (≤ 32 chars) + Urgency normal (header omitted = RFC default)', `${h['topic']} ${h['urgency']}`);

// ---- Real notification through the pipeline (chat while A has no open tab): high urgency ----
const conv = await call(B, 'GET', '/conversations?limit=50');
const convId = conv.json.data.items.find(c => c.otherUser.id === A.id)?.id;
ok(!!convId, 'conversation with the owner found');
const before = received.length;
await call(B, 'POST', `/conversations/${convId}/messages`, { clientMessageId: randomUUID(), body: 'push اختبار وصول عبر' });
const chatPush = await waitFor(() => received.slice(before).find(r => r.path === path1));
ok(chatPush?.payload?.notification?.title?.includes('مكتب الياسمين') && chatPush.headers['urgency'] === 'high',
  'chat message → push with Urgency high', `${chatPush?.payload?.notification?.title} ${chatPush?.headers?.urgency}`);
ok(chatPush?.payload?.notification?.data?.url?.startsWith('/ar/dashboard/messages/'), 'chat push opens the conversation', chatPush?.payload?.notification?.data?.url);
await call(A, 'POST', `/conversations/${convId}/read`, {});

// ---- 410 Gone → subscription removed ----
const goneSub = subscriber();
const gonePath = `/gone/${randomUUID()}`;
await register(A, gonePath, goneSub);
const test2 = await call(A, 'POST', '/push/test');
ok(test2.json.data.removed === 1, 'expired subscription (410) removed', JSON.stringify(test2.json.data));

// ---- Unsubscribe ----
const del = await call(A, 'DELETE', '/push/subscriptions', { endpoint: `http://localhost:${PORT}${path1}` });
ok(del.status === 200, 'unsubscribe');
const test3 = await call(A, 'POST', '/push/test');
ok(test3.status === 422 && test3.json.errors?.[0]?.code === 'Push.NoDevices', 'no devices left → clear message', String(test3.status));

server.close();
console.log(failures ? `\n${failures} FAILED` : '\nALL PASSED');
process.exit(failures ? 1 : 0);
