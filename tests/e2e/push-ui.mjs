// Browser push on the production build (service worker on): enable flow, real subscription, service-worker display of
// a push in the server's payload format, sign-out unsubscribes. Also checks hubs through the SSR proxy (WebSocket upgrade).
import path from 'node:path';
import http from 'node:http';
import crypto from 'node:crypto';
import puppeteer from 'puppeteer-core';
import { execSync } from 'node:child_process';
// Stand-in subscriptions of earlier runs (local mock endpoints) are removed first.
execSync(`sqlcmd -I -S "(localdb)\\MSSQLLocalDB" -d RealEstate_Dev -Q "DELETE FROM PushSubscriptions WHERE Endpoint LIKE 'http://localhost:%'"`);

// ---- Local mock push service + the subscriber's keys (stands in for the vendor push service) ----
const b64u = buf => Buffer.from(buf).toString('base64').replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
const hmac = (key, data) => crypto.createHmac('sha256', key).update(data).digest();
const ua = crypto.createECDH('prime256v1'); ua.generateKeys();
const authSecret = crypto.randomBytes(16);
function decrypt(body) {
  const salt = body.subarray(0, 16), idlen = body[20], asPublic = body.subarray(21, 21 + idlen), ct = body.subarray(21 + idlen);
  const ikm = hmac(hmac(authSecret, ua.computeSecret(asPublic)), Buffer.concat([Buffer.from('WebPush: info\0'), ua.getPublicKey(), asPublic, Buffer.from([1])]));
  const prk = hmac(salt, ikm);
  const cek = hmac(prk, Buffer.from('Content-Encoding: aes128gcm\0\x01', 'binary')).subarray(0, 16);
  const nonce = hmac(prk, Buffer.from('Content-Encoding: nonce\0\x01', 'binary')).subarray(0, 12);
  const d = crypto.createDecipheriv('aes-128-gcm', cek, nonce);
  d.setAuthTag(ct.subarray(ct.length - 16));
  const padded = Buffer.concat([d.update(ct.subarray(0, ct.length - 16)), d.final()]);
  return padded.subarray(0, padded.lastIndexOf(2)).toString('utf8');
}
const pushes = [];
const mock = http.createServer((req, res) => {
  const chunks = [];
  req.on('data', c => chunks.push(c));
  req.on('end', () => {
    // Only this run's subscription: leftovers of earlier runs (other keys) are acknowledged and ignored.
    if (fakeSub.endpoint.endsWith(req.url)) {
      try { pushes.push(decrypt(Buffer.concat(chunks))); } catch (e) { pushes.push(`ERR ${e.message}`); }
    }
    res.writeHead(201);
    res.end();
  });
});
await new Promise(r => mock.listen(9912, r));
const fakeSub = { endpoint: `http://localhost:9912/ep/${crypto.randomUUID()}`, p256dh: b64u(ua.getPublicKey()), auth: b64u(authSecret) };

const BASE = 'http://localhost:4000';
const SHOTS = path.resolve(import.meta.dirname, 'shots');
let failures = 0;
const ok = (cond, label, extra = '') => { console.log(`${cond ? 'PASS' : 'FAIL'}  ${label} ${extra}`); if (!cond) failures++; };
const note = (label, extra = '') => console.log(`NOTE  ${label} ${extra}`);
const sleep = ms => new Promise(r => setTimeout(r, ms));

const browser = await puppeteer.launch({ executablePath: 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', headless: true });
const ctx = await browser.createBrowserContext();
await ctx.overridePermissions(BASE, ['notifications']);
const page = await ctx.newPage();
await page.setViewport({ width: 1366, height: 900 });
page.on('pageerror', e => console.log(`  [pageerror] ${e.message}`));
const wsUrls = [];
page.on('request', r => { if (r.url().includes('/hubs/')) wsUrls.push(r.url()); });

await page.goto(`${BASE}/ar/auth/login`, { waitUntil: 'networkidle2' });
await page.evaluate(() => [...document.querySelectorAll('button.link')].find(b => b.textContent.includes('كلمة المرور'))?.click());
await page.waitForSelector('#identifier');
await page.type('#identifier', '0955222333');
await page.type('#password', 'Passw0rd1');
await page.click('button[type="submit"]');
await page.waitForFunction(() => !location.pathname.includes('/auth/'));

// Hub through the SSR proxy (same origin in production).
await sleep(2500);
const ssrLog = await page.evaluate(() => performance.getEntriesByType('resource').filter(e => e.name.includes('/hubs/notifications')).map(e => e.name));
ok(ssrLog.some(u => u.startsWith(`${BASE}/hubs/notifications/negotiate`)), 'NotificationHub negotiates on the site origin (SSR proxy)');

await page.goto(`${BASE}/ar/dashboard/notifications/settings`, { waitUntil: 'networkidle2' });
const swReady = await page.waitForFunction(() => navigator.serviceWorker?.controller !== null || false, { timeout: 45000 }).then(() => true).catch(() => false);
if (!swReady) await page.reload({ waitUntil: 'networkidle2' }); // first visit installs; the next load is controlled
const controlled = await page.evaluate(() => !!navigator.serviceWorker?.controller);
ok(controlled, 'service worker controls the page (production build)');

await page.waitForSelector('re-notification-settings .push-state');
const stateText = await page.$eval('re-notification-settings .push-state', e => e.textContent.trim());
ok(stateText.includes('غير مفعّلة'), 'push section: off on this device', stateText);
await page.screenshot({ path: path.join(SHOTS, 'push-settings-off.png') });

// ---- Enable: permission (granted by the test) + PushManager.subscribe + registration with the API ----
await page.click('re-notification-settings .push-actions .btn.primary');
const enabled = await page.waitForFunction(() => document.querySelector('re-notification-settings .push-state')?.className.includes('st-on'),
  { timeout: 20000 }).then(() => true).catch(() => false);
if (enabled) {
  ok(true, 'enabled: browser subscribed and registered');
  const endpoint = await page.evaluate(async () => (await (await navigator.serviceWorker.ready).pushManager.getSubscription())?.endpoint);
  note('push service of this browser', new URL(endpoint).host);
  await page.screenshot({ path: path.join(SHOTS, 'push-settings-on.png') });

  // Real send through the browser vendor's push service.
  await page.click('re-notification-settings .push-actions .btn:not(.primary):not(.danger)');
  await page.waitForSelector('.p-toast-message', { timeout: 15000 }).catch(() => null);
  const toast = await page.$eval('.p-toast-message', e => e.textContent).catch(() => '');
  ok(/إلى [1-9]/.test(toast), 'test push accepted by the push service', toast.trim().slice(0, 60));
  const shown = await page.waitForFunction(async () => (await (await navigator.serviceWorker.ready).getNotifications()).length > 0,
    { timeout: 20000, polling: 1000 }).then(() => true).catch(() => false);
  if (shown) ok(true, 'push delivered to this browser and shown');
  else note('real delivery to a headless browser not observed (vendor push service → headless instance); display is verified below via DevTools');
} else {
  const toast = await page.$eval('.p-toast-message', e => e.textContent).catch(() => '');
  note('headless browser could not create a real push subscription (no vendor push service here)', toast.trim().slice(0, 80));
}

// ---- Full chain with a stand-in PushManager pointing at the local mock push service ----
let chainPayload = null;
if (!enabled) {
  await page.evaluate(sub => {
    const keyBytes = s => Uint8Array.from(atob(s.replace(/-/g, '+').replace(/_/g, '/') + '==='.slice((s.length + 3) % 4)), c => c.charCodeAt(0)).buffer;
    let current = null;
    window.__unsubscribed = false;
    const make = () => ({
      endpoint: sub.endpoint, expirationTime: null, options: {},
      getKey: name => keyBytes(name === 'p256dh' ? sub.p256dh : sub.auth),
      toJSON: () => ({ endpoint: sub.endpoint, expirationTime: null, keys: { p256dh: sub.p256dh, auth: sub.auth } }),
      unsubscribe: async () => { current = null; window.__unsubscribed = true; return true; }
    });
    PushManager.prototype.subscribe = async function () { current = make(); return current; };
    PushManager.prototype.getSubscription = async function () { return current; };
  }, fakeSub);
  await page.reload({ waitUntil: 'networkidle2' });
  await page.evaluate(sub => {
    const keyBytes = s => Uint8Array.from(atob(s.replace(/-/g, '+').replace(/_/g, '/') + '==='.slice((s.length + 3) % 4)), c => c.charCodeAt(0)).buffer;
    let current = null;
    window.__unsubscribed = false;
    const make = () => ({
      endpoint: sub.endpoint, expirationTime: null, options: {},
      getKey: name => keyBytes(name === 'p256dh' ? sub.p256dh : sub.auth),
      toJSON: () => ({ endpoint: sub.endpoint, expirationTime: null, keys: { p256dh: sub.p256dh, auth: sub.auth } }),
      unsubscribe: async () => { current = null; window.__unsubscribed = true; return true; }
    });
    PushManager.prototype.subscribe = async function () { current = make(); return current; };
    PushManager.prototype.getSubscription = async function () { return current; };
  }, fakeSub);
  await page.waitForSelector('re-notification-settings .push-actions .btn.primary');
  await page.click('re-notification-settings .push-actions .btn.primary');
  const on = await page.waitForFunction(() => document.querySelector('re-notification-settings .push-state')?.className.includes('st-on'), { timeout: 15000 })
    .then(() => true).catch(() => false);
  ok(on, 'enable button → SwPush → subscription registered with the API (stand-in push service)');
  await page.screenshot({ path: path.join(SHOTS, 'push-settings-on.png') });

  if (on) {
    await page.click('re-notification-settings .push-actions .btn:not(.primary):not(.danger)');
    await page.waitForFunction(() => document.querySelector('.p-toast-message')?.textContent.includes('أُرسل'), { timeout: 15000 }).catch(() => null);
    const deadline = Date.now() + 10000;
    while (!pushes.length && Date.now() < deadline) await sleep(300);
    chainPayload = pushes[0] ?? null;
    const parsed = chainPayload && !chainPayload.startsWith('ERR') ? JSON.parse(chainPayload) : null;
    ok(parsed?.notification?.title === 'الإشعارات تعمل', '"send test" → API → push service → payload decrypted', parsed?.notification?.title ?? chainPayload);
  }
}

// ---- Service worker display: deliver a push (server format) through DevTools ----
const cdp = await page.target().createCDPSession();
await cdp.send('ServiceWorker.enable');
const registrationId = await new Promise(resolve => {
  cdp.on('ServiceWorker.workerRegistrationUpdated', e => {
    const reg = e.registrations.find(r => r.scopeURL.startsWith(BASE) && !r.isDeleted);
    if (reg) resolve(reg.registrationId);
  });
  setTimeout(() => resolve(null), 5000);
});
ok(!!registrationId, 'service worker registration found', String(registrationId));
const payload = JSON.stringify({
  notification: {
    title: 'رسالة جديدة من مكتب الياسمين للعقارات', body: 'هل الشقة متاحة؟', icon: '/icons/icon-192.png', lang: 'ar', dir: 'rtl',
    tag: 'conversation:e2e', renotify: true,
    data: { url: '/ar/dashboard/messages', onActionClick: { default: { operation: 'navigateLastFocusedOrOpen', url: '/ar/dashboard/messages' } } }
  }
});
await page.evaluate(async () => { for (const n of await (await navigator.serviceWorker.ready).getNotifications()) n.close(); });
await cdp.send('ServiceWorker.deliverPushMessage', { origin: BASE, registrationId, data: payload });
const displayed = await page.waitForFunction(async () => {
  const list = await (await navigator.serviceWorker.ready).getNotifications({ tag: 'conversation:e2e' });
  return list.length ? { title: list[0].title, body: list[0].body, dir: list[0].dir, url: list[0].data?.onActionClick?.default?.url } : null;
}, { timeout: 10000, polling: 500 }).then(h => h.jsonValue()).catch(() => null);
ok(displayed?.title === 'رسالة جديدة من مكتب الياسمين للعقارات' && displayed.dir === 'rtl' && displayed.url === '/ar/dashboard/messages',
  'service worker shows the push (title, rtl, click target)', JSON.stringify(displayed));

// ---- The exact bytes the server sent, shown by the service worker ----
if (chainPayload && !chainPayload.startsWith('ERR')) {
  await cdp.send('ServiceWorker.deliverPushMessage', { origin: BASE, registrationId, data: chainPayload });
  const fromServer = await page.waitForFunction(async () => {
    const list = await (await navigator.serviceWorker.ready).getNotifications({ tag: 'push-test' });
    return list.length ? list[0].title : null;
  }, { timeout: 10000, polling: 500 }).then(h => h.jsonValue()).catch(() => null);
  ok(fromServer === 'الإشعارات تعمل', 'service worker shows the push exactly as the server encrypted it', String(fromServer));

  // Sign out → this browser is unsubscribed.
  // A real mouse click on the visible menu entry (what a user does).
  await page.click('re-header .user-btn');
  await page.waitForSelector('.p-menu', { visible: true });
  const items = await page.$$('.p-menu .p-menu-item-content');
  for (const item of items) if ((await item.evaluate(e => e.textContent)).includes('تسجيل الخروج')) { await item.click(); break; }
  const unsubscribed = await page.waitForFunction(() => window.__unsubscribed === true, { timeout: 10000 }).then(() => true).catch(() => false);
  note('after sign-out click', JSON.stringify(await page.evaluate(() => ({ path: location.pathname, menu: [...document.querySelectorAll('.p-menu a, .p-menu li')].map(e => e.textContent.trim()).slice(0, 12), userBtn: !!document.querySelector('re-header .user-btn') }))));
  ok(unsubscribed, 'sign out → browser unsubscribed (a shared device stops getting the old account\'s notifications)');
}
mock.close();

// ---- Sign out unsubscribes this browser (real subscription) ----
if (enabled) {
  await page.evaluate(() => document.querySelector('re-header .user-btn')?.click());
  await sleep(300);
  await page.evaluate(() => [...document.querySelectorAll('.p-menu .menu-item, .p-menu a, .p-menu li')].find(e => e.textContent.includes('تسجيل الخروج'))?.click());
  await page.waitForFunction(async () => !(await (await navigator.serviceWorker.ready).pushManager.getSubscription()), { timeout: 10000, polling: 500 })
    .then(() => ok(true, 'sign out → browser unsubscribed (no notifications for the old account)'))
    .catch(() => ok(false, 'sign out → browser unsubscribed'));
}

await browser.close();
console.log(failures ? `\n${failures} FAILED` : '\nALL PASSED');
process.exit(failures ? 1 : 0);
