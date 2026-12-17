// Messages UI in the browser with two signed-in users in separate contexts: start from a listing, presence, quick
// replies, receipts, typing, refused message, photo, archive, mobile layout, English + dark.
import path from 'node:path';
import { writeFileSync } from 'node:fs';
import { ACCOUNTS, BASE, SHOTS, done, launchBrowser, ok, session, sleep, sql, testPng, texts } from './lib.mjs';

const LISTING = process.env.LISTING ?? '100007-apartment-for-sale-in-al-furqan-aleppo';
const REF = LISTING.split('-')[0];

// Fresh start: remove the buyer's conversation about this listing (reports reference it, so they go first).
const convOfBuyer = `SELECT c.Id FROM Conversations c JOIN Listings l ON l.Id = c.ListingId
  WHERE l.ReferenceNumber = ${REF} AND c.InitiatorId IN (SELECT Id FROM Users WHERE PhoneNumber LIKE '%${ACCOUNTS.buyer[0].slice(1)}')`;
sql(`DELETE FROM Reports WHERE ConversationId IN (${convOfBuyer}); DELETE FROM Messages WHERE ConversationId IN (${convOfBuyer}); DELETE FROM Conversations WHERE Id IN (${convOfBuyer})`);

const photo = path.join(SHOTS, 'chat-photo.png');
writeFileSync(photo, testPng());

const browser = await launchBrowser();
const { page: buyer } = await session(browser, ACCOUNTS.buyer);   // مكتب الياسمين — interested
const visible = (page, selector) => page.evaluateHandle(
  s => [...document.querySelectorAll(s)].find(e => e.getBoundingClientRect().width > 0) ?? null, selector);

// ---- Buyer: "Message on Dar" from the listing page ----
await buyer.goto(`${BASE}/ar/listings/${LISTING}`, { waitUntil: 'networkidle2' });
await buyer.waitForSelector('re-contact-panel button.chat');
const chatBtn = (await visible(buyer, 're-contact-panel button.chat')).asElement();
ok(!!chatBtn, 'listing page shows the "message" button');
await chatBtn.click();
await buyer.waitForFunction(() => /\/dashboard\/messages\/[0-9a-f-]{36}$/.test(location.pathname), { timeout: 15000 });
const conversationUrl = buyer.url();
const conversationId = conversationUrl.split('/').pop();
ok(true, 'opens the conversation page', conversationUrl.replace(BASE, ''));
await buyer.waitForSelector('re-composer .quick button');
ok((await texts(buyer, 're-composer .quick button')).length === 4, 'quick replies for a new conversation');
await sleep(800);
ok(!(await buyer.$eval('re-thread .status', e => e.textContent).catch(() => '')).includes('متصل الآن'),
  'presence: owner not online (not signed in anywhere)');
await buyer.screenshot({ path: path.join(SHOTS, 'chat-new-ar.png') });

// Quick reply → bubble with ✓ (sent)
await buyer.click('re-composer .quick button');
await buyer.waitForSelector('re-message-bubble.mine');
await buyer.waitForFunction(() => !document.querySelector('re-message-bubble.mine re-icon[name="clock"]'), { timeout: 8000 });
ok(await buyer.$('re-message-bubble.mine [aria-label="أُرسلت"], re-message-bubble.mine [aria-label="وصلت"]') !== null, 'own message acknowledged (✓)');

// ---- Owner signs in (any open tab counts as online), inbox shows it unread, opening it marks read ----
const { page: owner } = await session(browser, ACCOUNTS.owner);   // سامر — advertiser
await owner.goto(`${BASE}/ar/dashboard/messages`, { waitUntil: 'networkidle2' });
await owner.waitForSelector('re-conversation-list a.row.unread');
const firstRow = await owner.$eval('re-conversation-list a.row', a => ({
  href: a.getAttribute('href'), name: a.querySelector('.name').textContent.trim(), badge: a.querySelector('.badge')?.textContent.trim()
}));
ok(firstRow.href.endsWith(conversationId) && firstRow.name.includes('الياسمين') && firstRow.badge === '1', 'owner inbox: new conversation on top with 1 unread', JSON.stringify(firstRow));
ok((await owner.$eval('re-dashboard-layout .nav', n => n.textContent)).includes('الرسائل'), 'dashboard menu has "Messages"');
await buyer.waitForFunction(() => document.querySelector('re-thread .status')?.textContent.includes('متصل الآن'), { timeout: 8000 }).catch(() => null);
ok((await buyer.$eval('re-thread .status', e => e.textContent).catch(() => '')).includes('متصل الآن'), 'presence: owner shown online live after signing in');
await owner.screenshot({ path: path.join(SHOTS, 'chat-inbox-ar.png') });

await owner.$eval('re-conversation-list a.row.unread', a => a.click());
await owner.waitForSelector('re-thread re-message-bubble');
await buyer.waitForSelector('re-message-bubble.mine [aria-label="قُرئت"]', { timeout: 8000 }).catch(() => null);
ok(await buyer.$('re-message-bubble.mine [aria-label="قُرئت"]') !== null, 'buyer sees ✓✓ read live');

// ---- Typing indicator ----
await owner.type('#chat-composer', 'أهلاً');
await buyer.waitForFunction(() => document.querySelector('re-thread .typing')?.textContent.includes('يكتب'), { timeout: 6000 }).catch(() => null);
ok(await buyer.$('re-thread .typing') !== null, 'buyer sees "typing…"');
await owner.type('#chat-composer', ' وسهلاً، نعم الشقة متاحة ويمكن الزيارة يوم السبت.');
await owner.keyboard.press('Enter');
await buyer.waitForFunction(() => [...document.querySelectorAll('re-message-bubble:not(.mine) .text')].some(t => t.textContent.includes('السبت')), { timeout: 8000 }).catch(() => null);
ok((await texts(buyer, 're-message-bubble:not(.mine) .text')).some(t => t.includes('السبت')), 'buyer receives the reply live (Enter sends)');
ok(await buyer.$('re-thread .typing') === null, 'typing indicator cleared by the message');

// ---- Refused message (external link) shows the server reason, not sent ----
await buyer.type('#chat-composer', 'شوف هنا www.example.com');
await buyer.keyboard.press('Enter');
await buyer.waitForSelector('re-message-bubble .failure', { timeout: 8000 }).catch(() => null);
const failure = await buyer.$eval('re-message-bubble .failure', e => e.textContent).catch(() => '');
ok(failure.includes('لا يُسمح بروابط'), 'refused link: translated reason + retry / delete', failure.trim().slice(0, 60));
await buyer.$eval('re-message-bubble .failure button:last-of-type', b => b.click());   // delete
await sleep(300);
ok(await buyer.$('re-message-bubble .failure') === null, 'failed bubble deleted');

// ---- Photo ----
const input = await buyer.$('re-composer input[type="file"]');
await input.uploadFile(photo);
await owner.waitForFunction(() => {
  const img = document.querySelector('re-message-bubble:not(.mine) .photo img');
  return img && img.complete && img.naturalWidth > 0;
}, { timeout: 20000 }).catch(() => null);
const ownerImg = await owner.$eval('re-message-bubble:not(.mine) .photo img', i => ({ w: i.naturalWidth, src: i.getAttribute('src') })).catch(() => null);
ok(ownerImg?.w > 0 && ownerImg.src.includes('/attachments/') && ownerImg.src.includes('t='), 'owner sees the photo via a signed URL', ownerImg?.src?.slice(0, 70));

await owner.screenshot({ path: path.join(SHOTS, 'chat-thread-ar.png') });
await buyer.screenshot({ path: path.join(SHOTS, 'chat-thread-buyer-ar.png') });

// ---- Archive from the menu, back via filter ----
const rowHrefs = () => owner.$$eval('re-conversation-list a.row', as => as.map(a => a.getAttribute('href')));
const filter = index => owner.evaluate(i => [...document.querySelectorAll('re-conversation-list .filters button')][i].click(), index);
await owner.$eval('re-thread .menu-wrap .icon-btn', b => b.click());
await owner.$eval('re-thread .menu button:first-child', b => b.click());   // archive
await sleep(1000);
ok(!(await rowHrefs()).some(h => h.endsWith(conversationId)), 'archived: gone from the inbox');
await filter(2);
await owner.waitForFunction(id => [...document.querySelectorAll('re-conversation-list a.row')].some(a => a.getAttribute('href').endsWith(id)), { timeout: 8000 }, conversationId).catch(() => null);
ok((await rowHrefs()).some(h => h.endsWith(conversationId)), 'archived conversation under "Archived"');
await owner.$eval('re-thread .menu-wrap .icon-btn', b => b.click());
await owner.$eval('re-thread .menu button:first-child', b => b.click());   // unarchive
await filter(0);
await sleep(1000);
ok((await rowHrefs()).some(h => h.endsWith(conversationId)), 'unarchived: back in the inbox');

// ---- Mobile: thread only, back button ----
const { page: mobile } = await session(browser, ACCOUNTS.buyer, { width: 375 });
await mobile.goto(conversationUrl, { waitUntil: 'networkidle2' });
await mobile.waitForSelector('re-thread re-message-bubble');
const layout = await mobile.evaluate(() => ({
  inboxHidden: getComputedStyle(document.querySelector('.inbox')).display === 'none',
  back: getComputedStyle(document.querySelector('re-thread .back')).display !== 'none',
  overflow: document.documentElement.scrollWidth > window.innerWidth
}));
ok(layout.inboxHidden && layout.back && !layout.overflow, 'mobile: thread only, back button, no horizontal scroll', JSON.stringify(layout));
await mobile.screenshot({ path: path.join(SHOTS, 'chat-mobile-thread-ar.png') });
await mobile.$eval('re-thread .back', b => b.click());
await mobile.waitForSelector('re-conversation-list a.row');
ok(true, 'mobile: back shows the inbox');
await mobile.screenshot({ path: path.join(SHOTS, 'chat-mobile-inbox-ar.png') });

// ---- English + dark ----
await owner.emulateMediaFeatures([{ name: 'prefers-color-scheme', value: 'dark' }]);
await owner.goto(conversationUrl.replace('/ar/', '/en/'), { waitUntil: 'networkidle2' });
await owner.waitForSelector('re-thread re-message-bubble');
await sleep(500);
ok((await owner.$eval('re-thread .about small', e => e.textContent)).includes('About the listing'), 'English UI');
await owner.screenshot({ path: path.join(SHOTS, 'chat-thread-en-dark.png') });

await browser.close();
done();
