// Notifications UI in the browser: always-on NotificationHub (toasts, header badge, bell), notifications page, settings
// matrix, saved-search link, admin jobs-dashboard button, mobile bell, SessionRevoked. Restores the demo data.
import path from 'node:path';
import { randomUUID } from 'node:crypto';
import { ACCOUNTS, BASE, SHOTS, call, done, launchBrowser, login, ok, session, sleep, sql, sqlId } from './lib.mjs';

const toastText = page => page.$$eval('.p-toast-message', els => els.map(e => e.textContent.trim()).join(' | '));
const badge = (page, selector) => page.$eval(selector, e => Number(e.textContent.trim() || 0)).catch(() => 0);

const A = await login(ACCOUNTS.owner);   // owner (browser)
const B = await login(ACCOUNTS.buyer);   // other user (API only)
const admin = await login(ACCOUNTS.admin);

await call(A, 'POST', '/notifications/read-all');
const browser = await launchBrowser();
const { page: owner } = await session(browser, ACCOUNTS.owner);
await owner.goto(`${BASE}/ar`, { waitUntil: 'networkidle2' });
await sleep(1500);   // NotificationHub connects

// ---- Chat: toast + header badge while the owner is elsewhere on the site ----
const listing7 = sqlId(`SELECT Id FROM Listings WHERE ReferenceNumber=100007`);
const conv = await call(B, 'POST', '/conversations', { listingId: listing7 });   // existing or new
ok(conv.status === 200, 'test conversation (buyer ↔ owner about 100007)', conv.json?.data?.id);
const convId = conv.json.data.id;
const messagesBadge = 're-header a[href$="/dashboard/messages"] .badge';
const badgeBefore = await badge(owner, messagesBadge);
await call(B, 'POST', `/conversations/${convId}/messages`, { clientMessageId: randomUUID(), body: 'هل يمكن تخفيض السعر قليلاً؟' });
await owner.waitForSelector('.p-toast-message', { timeout: 8000 }).catch(() => null);
const t1 = await toastText(owner);
ok(t1.includes('رسالة جديدة من') && t1.includes('تخفيض السعر'), 'toast for a new message on any page', t1.slice(0, 80));
await owner.waitForFunction((s, n) => Number(document.querySelector(s)?.textContent.trim() || 0) > n, { timeout: 8000 }, messagesBadge, badgeBefore).catch(() => null);
const badgeAfter = await badge(owner, messagesBadge);
ok(badgeAfter === badgeBefore + 1, 'header messages badge +1 live', `${badgeBefore} → ${badgeAfter}`);
await owner.screenshot({ path: path.join(SHOTS, 'notif-chat-toast.png') });

// ---- Moderation: bell badge + toast + item, open it ----
const listing11 = sqlId(`SELECT Id FROM Listings WHERE ReferenceNumber=100011`);
await call(A, 'POST', `/listings/${listing11}/submit`);
const bellBadge = 're-notification-bell .badge';
const bellBefore = await badge(owner, bellBadge);
await call(admin, 'POST', `/admin/listings/${listing11}/reject`, { reason: 'الوصف قصير جداً' });
await owner.waitForFunction((s, n) => Number(document.querySelector(s)?.textContent ?? 0) > n, { timeout: 10000 }, bellBadge, bellBefore).catch(() => null);
const bellAfter = await badge(owner, bellBadge);
ok(bellAfter === bellBefore + 1, 'bell badge +1 live', `${bellBefore} → ${bellAfter}`);
ok((await toastText(owner)).includes('إعلانك يحتاج إلى تعديل'), 'toast for the rejection');

await owner.$eval('re-notification-bell .bell', b => b.click());
await owner.waitForSelector('re-notification-bell .item.unread');
const firstItem = await owner.$eval('re-notification-bell .item', e => e.textContent);
ok(firstItem.includes('الوصف قصير جداً'), 'bell panel: newest item on top', firstItem.trim().slice(0, 60));
await owner.screenshot({ path: path.join(SHOTS, 'notif-bell-ar.png') });
await owner.$eval('re-notification-bell .item', e => e.click());   // a toast may cover it: click in the page
await owner.waitForFunction(() => location.pathname.endsWith('/dashboard/listings'), { timeout: 8000 }).catch(() => null);
ok(owner.url().endsWith('/ar/dashboard/listings'), 'click opens the link (localized)');
await sleep(500);
const bellAfterOpen = await badge(owner, bellBadge);
ok(bellAfterOpen === bellAfter - 1, 'opened item is read (badge −1)', String(bellAfterOpen));

// ---- Notifications page ----
await owner.goto(`${BASE}/ar/dashboard/notifications`, { waitUntil: 'networkidle2' });
await owner.waitForSelector('re-notifications-page .row');
const rows = await owner.$$eval('re-notifications-page .row', r => r.length);
ok(rows > 0, 'notifications page lists items', String(rows));
await owner.select('re-notifications-page select', 'ListingRejected');
await sleep(800);
const kinds = await owner.$$eval('re-notifications-page .kind', k => [...new Set(k.map(x => x.textContent.trim()))]);
ok(kinds.length === 1 && kinds[0] === 'رفض الإعلان', 'type filter', kinds.join(','));
await owner.select('re-notifications-page select', '');
await sleep(500);
// Live arrival while on the page (the bell was never opened on this page load)
await call(B, 'POST', `/conversations/${convId}/messages`, { clientMessageId: randomUUID(), body: 'وهل يوجد موقف سيارة؟' });
await owner.waitForFunction(() => document.querySelector('re-notifications-page .row')?.textContent.includes('موقف سيارة'), { timeout: 8000 }).catch(() => null);
ok((await owner.$eval('re-notifications-page .row', r => r.textContent)).includes('موقف سيارة'), 'new notification appears on top while the page is open');
await owner.screenshot({ path: path.join(SHOTS, 'notif-page-ar.png') });
if (await owner.$('re-notifications-page .actions button')) await owner.$eval('re-notifications-page .actions button', b => b.click());
await sleep(800);
ok(await owner.$(bellBadge) === null, 'mark all read → bell badge gone');

// ---- Settings ----
await owner.goto(`${BASE}/ar/dashboard/notifications/settings`, { waitUntil: 'networkidle2' });
await owner.waitForSelector('re-notification-settings table.matrix');
const smsRejected = 're-notification-settings tr:nth-child(3) td:nth-child(5) input';   // ListingRejected row, SMS column
ok(await owner.$eval(smsRejected, i => i.checked), 'default: SMS on for rejected listings');
ok(await owner.$eval('re-notification-settings tbody tr:first-child td:nth-child(2) input', i => i.disabled && i.checked), 'in-app column locked on');
await owner.$eval(smsRejected, i => i.click());
await owner.$eval('#quiet-enabled', i => i.click());
await owner.waitForSelector('re-notification-settings input[type="time"]');
await owner.$eval('#digest', i => i.click());
await owner.$eval('re-notification-settings button[type="submit"]', b => b.click());
await owner.waitForFunction(() => document.querySelector('.p-toast-message')?.textContent.includes('حُفظت'), { timeout: 8000 }).catch(() => null);
await owner.screenshot({ path: path.join(SHOTS, 'notif-settings-ar.png'), fullPage: true });
const saved = (await call(A, 'GET', '/notifications/settings')).json.data;
const browserZone = await owner.evaluate(() => Intl.DateTimeFormat().resolvedOptions().timeZone);   // quiet hours use the device zone
const sms = saved.types.find(t => t.type === 'ListingRejected').channels.find(c => c.channel === 'Sms').enabled;
ok(!sms && saved.quietHoursEnabled && saved.weeklyDigestEnabled && saved.timeZone === browserZone, 'settings saved to the server (time zone of the device)',
  JSON.stringify({ sms, quiet: saved.quietHoursEnabled, from: saved.quietHoursStart, tz: saved.timeZone, digest: saved.weeklyDigestEnabled }));
await call(A, 'PUT', '/notifications/settings', {   // restore the defaults
  preferences: [{ type: 'ListingRejected', channel: 'Sms', enabled: true }],
  quietHoursEnabled: false, timeZone: 'Asia/Damascus', soundEnabled: true, weeklyDigestEnabled: false
});

// ---- Saved-search link ----
const badCity = await call(A, 'POST', '/saved-searches', { name: 'e2e-bad', filters: { cityId: 999999 }, notificationsEnabled: false, frequency: 'Daily' });
ok(badCity.status === 422 && badCity.json?.errors?.[0]?.code === 'SavedSearch.InvalidFilters', 'unknown city in a saved search → 422', String(badCity.status));
const ss = await call(A, 'POST', '/saved-searches', { name: 'e2e-link', filters: { cityId: 101, offerType: 'Rent', minBedrooms: 2 }, notificationsEnabled: false, frequency: 'Daily' });
ok(ss.status === 200, 'saved search created', `${ss.status} ${ss.json?.message ?? ''}`);
await owner.goto(`${BASE}/ar/search?savedSearch=${ss.json.data.id}`, { waitUntil: 'networkidle2' });
await owner.waitForFunction(() => !location.search.includes('savedSearch'), { timeout: 8000 }).catch(() => null);
const searchUrl = new URL(owner.url());
ok(searchUrl.searchParams.get('cityId') === '101' && searchUrl.searchParams.get('offerType') === 'Rent' && searchUrl.searchParams.get('minBedrooms') === '2',
  '?savedSearch= replaced by the search filters', searchUrl.search);
await call(A, 'DELETE', `/saved-searches/${ss.json.data.id}`);

// ---- Admin: jobs dashboard button ----
const { page: adminPage, ctx: adminCtx } = await session(browser, ACCOUNTS.admin);
await adminPage.goto(`${BASE}/ar/admin`, { waitUntil: 'networkidle2' });
await adminPage.waitForSelector('re-admin-layout button.jobs');
const newTab = new Promise(resolve => adminCtx.once('targetcreated', t => resolve(t)));
await adminPage.click('re-admin-layout button.jobs');
const jobsPage = await (await newTab).page();
await jobsPage.waitForFunction(() => location.pathname.startsWith('/hangfire') && document.title.includes('Dar'), { timeout: 15000 }).catch(() => null);
ok(jobsPage.url().includes('/hangfire') && (await jobsPage.title()).includes('Background jobs'), 'admin button opens the Hangfire dashboard', jobsPage.url());
await jobsPage.screenshot({ path: path.join(SHOTS, 'hangfire-dashboard.png') });

// ---- Mobile bell ----
const { page: phone } = await session(browser, ACCOUNTS.owner, { width: 375 });
await phone.goto(`${BASE}/ar`, { waitUntil: 'networkidle2' });
await phone.$eval('re-notification-bell .bell', b => b.click());
await phone.waitForSelector('re-notification-bell .panel');
const panel = await phone.$eval('re-notification-bell .panel', p => { const r = p.getBoundingClientRect(); return { l: Math.round(r.left), r: Math.round(r.right), w: innerWidth }; });
ok(panel.l >= 0 && panel.r <= panel.w, 'mobile: bell panel fits the screen', JSON.stringify(panel));
await phone.screenshot({ path: path.join(SHOTS, 'notif-bell-mobile.png') });

// ---- SessionRevoked: "sign out everywhere" from another device ----
const other = await login(ACCOUNTS.owner);
await call(other, 'POST', '/auth/logout', { allDevices: true });
await owner.waitForFunction(() => location.pathname.includes('/auth/login'), { timeout: 15000 }).catch(() => null);
ok(owner.url().includes('/auth/login'), 'signed out everywhere → this tab goes to login', owner.url().replace(BASE, ''));
await sleep(1500);
const expiredToasts = (await toastText(owner)).split('انتهت').length - 1;
ok(expiredToasts === 1, 'session-expired message shown once', `count=${expiredToasts}`);

ok(sql(`SELECT Status FROM Listings WHERE ReferenceNumber=100011`) === '3', 'listing 100011 back to Rejected');
await browser.close();
done();
