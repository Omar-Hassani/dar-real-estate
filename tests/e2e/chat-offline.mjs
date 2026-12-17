// Offline → message queued → back online → reconnect, catch-up and automatic resend.
import puppeteer from 'puppeteer-core';
import { execSync, spawn } from 'node:child_process';
import { openSync } from 'node:fs';

/** Real outage: kill the API process, later start it again (same command and settings as in development). */
const stopApi = () => execSync('powershell -NoProfile -Command "Get-NetTCPConnection -LocalPort 5056 -State Listen | ForEach-Object { Stop-Process -Id $_.OwningProcess -Force }"');
const startApi = () => {
  const log = openSync(process.env.API_LOG, 'a');
  spawn('dotnet', ['run', '--no-build', '--project', 'src/RealEstate.API', '--launch-profile', 'http'], {
    cwd: 'D:/ApartmentSystem', detached: true, stdio: ['ignore', log, log], windowsHide: true,
    env: { ...process.env, ConnectionStrings__DefaultConnection: 'Server=(localdb)\\MSSQLLocalDB;Database=RealEstate_Dev;Trusted_Connection=True;TrustServerCertificate=True' }
  }).unref();
};

const BASE = 'http://localhost:4200';
const URL_PATH = process.env.CONV;
let failures = 0;
const ok = (cond, label, extra = '') => { console.log(`${cond ? 'PASS' : 'FAIL'}  ${label} ${extra}`); if (!cond) failures++; };

const browser = await puppeteer.launch({ executablePath: 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', headless: true });
const page = await browser.newPage();
await page.setViewport({ width: 1366, height: 860 });
await page.goto(`${BASE}/ar/auth/login`, { waitUntil: 'networkidle2' });
await page.evaluate(() => [...document.querySelectorAll('button.link')].find(b => b.textContent.includes('كلمة المرور'))?.click());
await page.waitForSelector('#identifier');
await page.type('#identifier', '0944111222');
await page.type('#password', 'Passw0rd1');
await page.click('button[type="submit"]');
await page.waitForFunction(() => !location.pathname.includes('/auth/'));

await page.goto(`${BASE}/ar/dashboard/messages/${URL_PATH}`, { waitUntil: 'networkidle2' });
await page.waitForSelector('re-thread re-message-bubble');
await new Promise(r => setTimeout(r, 1500));

stopApi();
await page.waitForSelector('re-messages-page .banner', { timeout: 30000 }).catch(() => null);
ok(await page.$('re-messages-page .banner') !== null, 'offline: "reconnecting" banner');

const text = `رسالة كُتبت دون اتصال ${Date.now()}`;
await page.type('#chat-composer', text);
await page.keyboard.press('Enter');
await page.waitForFunction(t => [...document.querySelectorAll('re-message-bubble.mine')].some(b => b.textContent.includes(t) && b.querySelector('.failure, re-icon[name="clock"]')), { timeout: 15000 }, text).catch(() => null);
const pendingState = await page.evaluate(t => {
  const b = [...document.querySelectorAll('re-message-bubble.mine')].find(x => x.textContent.includes(t));
  return b ? (b.querySelector('.failure') ? 'failed' : b.querySelector('re-icon[name="clock"]') ? 'sending' : 'sent') : 'missing';
}, text);
ok(pendingState === 'failed' || pendingState === 'sending', 'message kept locally while offline', pendingState);

startApi();
await page.waitForFunction(t => {
  const b = [...document.querySelectorAll('re-message-bubble.mine')].find(x => x.textContent.includes(t));
  return b && !b.querySelector('.failure') && !b.querySelector('re-icon[name="clock"]');
}, { timeout: 45000 }, text).catch(() => null);
const finalState = await page.evaluate(t => {
  const b = [...document.querySelectorAll('re-message-bubble.mine')].filter(x => x.textContent.includes(t));
  return { count: b.length, failed: b.some(x => x.querySelector('.failure')) };
}, text);
ok(finalState.count === 1 && !finalState.failed, 'back online: sent automatically, exactly once', JSON.stringify(finalState));
await page.waitForFunction(() => !document.querySelector('re-messages-page .banner'), { timeout: 30000 }).catch(() => null);
ok(await page.$('re-messages-page .banner') === null, 'banner gone after reconnect');

await browser.close();
console.log(failures ? `\n${failures} FAILED` : '\nALL PASSED');
process.exit(failures ? 1 : 0);
