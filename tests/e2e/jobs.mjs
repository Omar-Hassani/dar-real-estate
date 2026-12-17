// Hangfire end to end: server + schedules, dashboard access, instant / daily saved-search alerts, price drop,
// expiry reminder + expiry, weekly email digest. Restores the demo data at the end.
import { readdirSync } from 'node:fs';
import path from 'node:path';
import { ACCOUNTS, API, call, done, login, ok, sleep, sql, waitFor } from './lib.mjs';

const latest = async (user, type) => (await call(user, 'GET', `/notifications?type=${type}&pageSize=1`)).json.data.items[0];

const A = await login(ACCOUNTS.owner);      // owner
const B = await login(ACCOUNTS.buyer);      // interested user
const admin = await login(ACCOUNTS.admin);

// ---- Hangfire is up, schedules registered ----
const servers = Number(sql(`SELECT COUNT(*) FROM hangfire.Server`));
ok(servers >= 1, 'Hangfire server registered in SQL Server', `servers=${servers}`);
const recurring = sql(`SELECT Value FROM hangfire.[Set] WHERE [Key]='recurring-jobs' ORDER BY Value`).split('\n');
ok(['listings-expire', 'listings-expiry-reminders', 'saved-search-digest-daily', 'saved-search-digest-weekly', 'weekly-email-digest', 'maintenance-cleanup', 'listings-featured-cleanup']
  .every(id => recurring.includes(id)), 'all recurring jobs registered', recurring.join(','));
const cron = id => sql(`SELECT Value FROM hangfire.Hash WHERE [Key]='recurring-job:${id}' AND Field='Cron'`);
ok(cron('saved-search-digest-daily') === '0 5 * * *' && cron('weekly-email-digest') === '0 8 * * 5', 'Damascus times as UTC cron (08:00 → 05:00, Fri 11:00 → 08:00)');

// ---- Dashboard access ----
ok((await fetch(`${API}/hangfire`)).status === 401, 'dashboard without session → 401');
ok((await call(A, 'POST', '/admin/jobs/dashboard-session')).status === 403, 'non-admin cannot open a session');
const session = await call(admin, 'POST', '/admin/jobs/dashboard-session');
const setCookie = session.headers.get('set-cookie') ?? '';
ok(session.status === 200 && /dar_jobs=.+path=\/hangfire.+httponly/i.test(setCookie) && /samesite=strict/i.test(setCookie), 'session cookie: HttpOnly, path=/hangfire, SameSite=Strict', session.json?.data?.url);
const cookie = setCookie.split(';')[0];
const dash = await fetch(`${API}/hangfire`, { headers: { Cookie: cookie } });
ok(dash.status === 200 && (await dash.text()).includes('Dar — Background jobs'), 'dashboard opens with the cookie');
ok((await fetch(`${API}/hangfire`, { headers: { Cookie: 'dar_jobs=forged' } })).status === 401, 'forged cookie → 401');
const trigger = async id => {
  const r = await fetch(`${API}/hangfire/recurring/trigger`, { method: 'POST', headers: { Cookie: cookie, 'Content-Type': 'application/x-www-form-urlencoded' }, body: `jobs[]=${id}` });
  return r.status;
};

// ---- Instant saved-search match on approval ----
const target = sql(`SELECT CONVERT(varchar(36), Id) + '|' + CAST(CityId AS varchar) + '|' + CAST(OfferType AS varchar) FROM Listings WHERE ReferenceNumber=100011`).split('|');
const [listingIdUpper, cityId, offerType] = target;
const listingId = listingIdUpper.toLowerCase();   // JSON ids are lowercase
const offerName = { 1: 'Sale', 2: 'Rent' }[offerType];
const govId = sql(`SELECT GovernorateId FROM Listings WHERE ReferenceNumber=100011`);
sql(`DELETE FROM SavedSearches WHERE UserId='${B.id}' AND Name LIKE 'e2e-%'`);
const instant = await call(B, 'POST', '/saved-searches', { name: 'e2e-instant', filters: { governorateId: Number(govId), cityId: Number(cityId), offerType: offerName }, notificationsEnabled: true, frequency: 'Instant' });
const daily = await call(B, 'POST', '/saved-searches', { name: 'e2e-daily', filters: { cityId: Number(cityId), offerType: offerName }, notificationsEnabled: true, frequency: 'Daily' });
const nonMatching = await call(B, 'POST', '/saved-searches', { name: 'e2e-nomatch', filters: { cityId: Number(cityId), offerType: offerName, minArea: 99999 }, notificationsEnabled: true, frequency: 'Instant' });
ok(instant.status === 200 && daily.status === 200 && nonMatching.status === 200, 'saved searches created (instant, daily, non-matching)');
// The daily search's window starts two days ago.
sql(`UPDATE SavedSearches SET LastNotifiedAt = DATEADD(day, -2, SYSUTCDATETIME()) WHERE Id='${daily.json.data.id}'`);

const before = (await latest(B, 'SavedSearchMatch'))?.id;
ok((await call(A, 'POST', `/listings/${listingId}/submit`)).status === 200, 'owner submits 100011');
ok((await call(admin, 'POST', `/admin/listings/${listingId}/approve`, { note: 'e2e' })).status === 200, 'admin approves → published');
const match = await waitFor(async () => { const n = await latest(B, 'SavedSearchMatch'); return n && n.id !== before ? n : null; });
ok(match?.title === 'إعلان جديد يطابق «e2e-instant»' && match.linkPath.startsWith('/listings/100011-'), 'instant match notification via Hangfire', match?.title);
ok(sql(`SELECT COUNT(*) FROM hangfire.Job WHERE InvocationData LIKE '%SavedSearchMatchAsync%' AND StateName='Succeeded'`) !== '0', 'alert job ran on the "alerts" queue and succeeded');
ok(sql(`SELECT CASE WHEN LastNotifiedAt IS NULL THEN 0 ELSE 1 END FROM SavedSearches WHERE Id='${nonMatching.json.data.id}'`) === '0', 'non-matching search (minArea) not notified');

// ---- Daily digest (triggered from the dashboard) ----
ok(await trigger('saved-search-digest-daily') < 400, 'trigger daily digest from the dashboard');
const digest = await waitFor(async () => { const n = await latest(B, 'SavedSearchMatch'); return n && n.title.includes('e2e-daily') ? n : null; });
ok(digest && /\(\d+\)/.test(digest.title) && digest.linkPath === `/search?savedSearch=${daily.json.data.id}`, 'daily digest notification', digest?.title);

// ---- Price drop ----
await call(B, 'POST', `/favorites/${listingId}`);
const edit = (await call(A, 'GET', `/listings/${listingId}/edit`)).json.data.data;   // { data: ListingUpsertRequest, … }
const originalPrice = edit.price;
const dropBefore = (await latest(B, 'PriceDrop'))?.id;   // an earlier run may have left one for the same listing
const lowered = await call(A, 'PUT', `/listings/${listingId}`, { ...edit, price: Math.round(originalPrice * 0.9) });
ok(lowered.status === 200, 'owner lowers the price by 10 %', `${lowered.status} ${lowered.json?.message ?? ''}`);
const drop = await waitFor(() => latest(B, 'PriceDrop').then(n => n && n.id !== dropBefore && n.data?.listingId === listingId ? n : null));
ok(drop?.body?.includes('(−10%)'), 'price-drop notification', drop?.body);
const again = await call(A, 'PUT', `/listings/${listingId}`, { ...edit, price: Math.round(originalPrice * 0.9) });
await sleep(2500);
const afterAgain = await latest(B, 'PriceDrop');
ok(again.status === 200 && afterAgain?.id === drop?.id, 'same price again → no second alert', `${again.status} ${again.json?.message ?? ''} ${afterAgain?.id === drop?.id ? '' : afterAgain?.body}`);
await call(A, 'PUT', `/listings/${listingId}`, { ...edit, price: originalPrice });   // restore
await call(B, 'DELETE', `/favorites/${listingId}`);

// ---- Expiry reminder + expiry ----
sql(`UPDATE Listings SET ExpiresAt = DATEADD(day, 2, SYSUTCDATETIME()), ExpiryReminderSentAt = NULL WHERE Id='${listingId}'`);
const reminderBefore = (await latest(A, 'ListingExpiringSoon'))?.id;
await trigger('listings-expiry-reminders');
const reminder = await waitFor(() => latest(A, 'ListingExpiringSoon').then(n => n && n.id !== reminderBefore && n.data?.listingId === listingId && n.body.includes('2') ? n : null));
ok(reminder?.body?.includes('100011'), 'expiry reminder', reminder?.body);
ok(sql(`SELECT CASE WHEN ExpiryReminderSentAt IS NULL THEN 0 ELSE 1 END FROM Listings WHERE Id='${listingId}'`) === '1', 'reminder sent only once (flag stored)');

sql(`UPDATE Listings SET ExpiresAt = DATEADD(minute, -1, SYSUTCDATETIME()) WHERE Id='${listingId}'`);
const expiredBefore = (await latest(A, 'ListingExpired'))?.id;
await trigger('listings-expire');
const expired = await waitFor(() => latest(A, 'ListingExpired').then(n => n && n.id !== expiredBefore && n.data?.listingId === listingId ? n : null));
ok(expired && sql(`SELECT Status FROM Listings WHERE Id='${listingId}'`) === '6', 'expired + owner notified', expired?.body);

// ---- Weekly email digest ----
sql(`UPDATE Users SET Email='sami.e2e@example.com', NormalizedEmail='SAMI.E2E@EXAMPLE.COM' WHERE Id='${A.id}'`);
await call(A, 'PUT', '/notifications/settings', { quietHoursEnabled: false, soundEnabled: true, weeklyDigestEnabled: true });
const mailDir = path.resolve(import.meta.dirname, '../../src/RealEstate.API/logs/dev-mail');   // Email:DevOutputDirectory
const mailsBefore = new Set(readdirSync(mailDir));
await trigger('weekly-email-digest');
const mail = await waitFor(() => readdirSync(mailDir).find(f => !mailsBefore.has(f)));
ok(!!mail, 'weekly digest email written', mail);

// ---- Cleanup: demo data as before ----
sql(`UPDATE Listings SET Status = 3, ExpiresAt = NULL, ExpiryReminderSentAt = NULL, PublishedAt = NULL WHERE Id='${listingId}'`);
sql(`DELETE FROM SavedSearches WHERE UserId='${B.id}' AND Name LIKE 'e2e-%'; DELETE FROM UserNotificationSettings WHERE UserId='${A.id}'; UPDATE Users SET Email=NULL, NormalizedEmail=NULL WHERE Id='${A.id}'`);
ok(sql(`SELECT Status FROM Listings WHERE ReferenceNumber=100011`) === '3', 'listing 100011 back to Rejected');
console.log(`\nmail: ${mail ? `${mailDir}/${mail}` : '-'}`);
done();
