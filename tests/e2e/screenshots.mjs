// Screenshots for the project README → docs/screenshots/*.png (run from PowerShell with the API and site running).
import path from 'node:path';
import { mkdirSync } from 'node:fs';
import { ACCOUNTS, BASE, launchBrowser, session, sleep } from './lib.mjs';

const OUT = path.resolve(import.meta.dirname, '../../docs/screenshots');
mkdirSync(OUT, { recursive: true });
const LISTING = process.env.LISTING ?? '100007-apartment-for-sale-in-al-furqan-aleppo';

const browser = await launchBrowser();

async function shoot(page, url, file, { dark = false, wait = 1500, action } = {}) {
  await page.emulateMediaFeatures([{ name: 'prefers-color-scheme', value: dark ? 'dark' : 'light' }]);
  await page.goto(`${BASE}${url}`, { waitUntil: 'networkidle2' });
  await sleep(wait);
  if (action) { await action(page); await sleep(800); }
  await page.screenshot({ path: path.join(OUT, file) });
  console.log('saved', file);
}

// ---- Public pages (anonymous, desktop) ----
const guestCtx = await browser.createBrowserContext();
const guest = await guestCtx.newPage();
await guest.setViewport({ width: 1440, height: 900 });
await shoot(guest, '/ar', 'home-ar.png');
await shoot(guest, '/en', 'home-en-dark.png', { dark: true });
await shoot(guest, '/ar/search', 'search-ar.png');
await shoot(guest, `/ar/listings/${LISTING}`, 'listing-ar.png');

// ---- Mobile ----
const phone = await guestCtx.newPage();
await phone.setViewport({ width: 390, height: 844, deviceScaleFactor: 2, isMobile: true, hasTouch: true });
await shoot(phone, '/ar', 'mobile-home-ar.png');
await shoot(phone, `/ar/listings/${LISTING}`, 'mobile-listing-ar.png');

// ---- Signed in: owner ----
const { page: owner } = await session(browser, ACCOUNTS.owner, { width: 1440 });
await owner.setViewport({ width: 1440, height: 900 });
await shoot(owner, '/ar/dashboard/listings', 'dashboard-listings-ar.png');
await owner.goto(`${BASE}/ar/dashboard/messages`, { waitUntil: 'networkidle2' });
await owner.waitForSelector('re-conversation-list a.row', { timeout: 15000 }).catch(() => null);
const firstConversation = await owner.$eval('re-conversation-list a.row', a => a.getAttribute('href')).catch(() => null);
if (firstConversation) await shoot(owner, firstConversation, 'chat-ar.png', { wait: 2500 });
await shoot(owner, '/ar', 'notifications-bell-ar.png', {
  action: p => p.$eval('re-notification-bell .bell', b => b.click())
});
await shoot(owner, '/ar/dashboard/notifications/settings', 'notification-settings-ar.png');

// ---- Signed in: admin ----
const { page: admin } = await session(browser, ACCOUNTS.admin, { width: 1440 });
await admin.setViewport({ width: 1440, height: 900 });
await shoot(admin, '/ar/admin', 'admin-ar.png');

await browser.close();
