// Shared helpers for the end-to-end scripts (API calls, SignalR hubs, SQL, browser sessions, a test image).
import { execSync } from 'node:child_process';
import path from 'node:path';
import zlib from 'node:zlib';
import { mkdirSync } from 'node:fs';
import * as signalR from '@microsoft/signalr';

export const API = process.env.API ?? 'http://localhost:5056';
export const BASE = process.env.BASE ?? 'http://localhost:4200';
export const SHOTS = path.resolve(import.meta.dirname, 'shots');
mkdirSync(SHOTS, { recursive: true });

/** Demo accounts from the seed data. */
export const ACCOUNTS = {
  owner: ['0955222333', 'Passw0rd1'],        // سامر — advertiser with published listings
  buyer: ['0944111222', 'Passw0rd1'],        // مكتب الياسمين — the interested party
  admin: ['admin@example.com', 'Admin12345']
};

let failures = 0;
export const ok = (cond, label, extra = '') => {
  console.log(`${cond ? 'PASS' : 'FAIL'}  ${label} ${extra}`);
  if (!cond) failures++;
};
export const note = (label, extra = '') => console.log(`NOTE  ${label} ${extra}`);
export const sleep = ms => new Promise(r => setTimeout(r, ms));
export function done() {
  console.log(failures ? `\n${failures} FAILED` : '\nALL PASSED');
  process.exit(failures ? 1 : 0);
}

export async function waitFor(fn, ms = 15000, every = 300) {
  const end = Date.now() + ms;
  while (Date.now() < end) {
    const value = await fn();
    if (value) return value;
    await sleep(every);
  }
  return null;
}

// ---------- API ----------

/** Logs in; waits out the strict auth rate limit (429) when scripts run back to back. */
export async function login([identifier, password]) {
  let r;
  for (let attempt = 0; attempt < 6; attempt++) {
    r = await fetch(`${API}/api/v1/auth/login`, {
      method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ identifier, password })
    });
    if (r.status !== 429) break;
    const wait = Number(r.headers.get('retry-after')) || 20;
    console.log(`  (login rate limited, waiting ${wait}s)`);
    await sleep(wait * 1000);
  }
  const j = await r.json();
  if (!j.data) throw new Error(`login ${identifier} failed: ${r.status} ${j.message}`);
  return { token: j.data.accessToken, id: j.data.user.id, name: j.data.user.fullName };
}

/** JSON call; `lang` sets ?lang= (Arabic by default, like the site). */
export async function call(user, method, p, body, lang = 'ar') {
  const r = await fetch(`${API}/api/v1${p}${p.includes('?') ? '&' : '?'}lang=${lang}`, {
    method,
    headers: { ...(user ? { Authorization: `Bearer ${user.token}` } : {}), ...(body ? { 'Content-Type': 'application/json' } : {}) },
    body: body ? JSON.stringify(body) : undefined
  });
  const text = await r.text();
  return { status: r.status, json: text ? JSON.parse(text) : null, headers: r.headers };
}

/** A SignalR connection that records every server event (`of(name)` filters them). */
export function hub(user, hubPath, lang = 'ar') {
  const events = [];
  const conn = new signalR.HubConnectionBuilder()
    .withUrl(`${API}${hubPath}?lang=${lang}`, { accessTokenFactory: () => user.token })
    .configureLogging(signalR.LogLevel.Error)
    .build();
  for (const e of ['MessageReceived', 'MessagesDelivered', 'MessagesRead', 'TypingChanged', 'PresenceChanged', 'ConversationUpdated',
    'ConversationRemoved', 'ChatUnreadCountChanged', 'SessionRevoked', 'NotificationReceived', 'NotificationUnreadCountChanged'])
    conn.on(e, p => { events.push({ e, p }); });   // braces: a returned value would be sent back as a client result
  return { conn, events, of: name => events.filter(x => x.e === name).map(x => x.p) };
}

// ---------- SQL Server (LocalDB dev database) ----------

/** Runs SQL and returns the trimmed text output (-I: QUOTED_IDENTIFIER, needed by tables with filtered indexes). */
export const sql = q => execSync(
  `sqlcmd -I -S "(localdb)\\MSSQLLocalDB" -d RealEstate_Dev -h -1 -W -s "|" -Q "SET NOCOUNT ON; ${q.replace(/\s+/g, ' ')}"`,   // one line: a newline would end the shell command
  { encoding: 'utf8' }).replace(/\r/g, '').trim();

/** Lowercase GUID as JSON returns it (sqlcmd prints uppercase). */
export const sqlId = q => sql(q).toLowerCase();

// ---------- Browser ----------

export async function launchBrowser() {
  const { default: puppeteer } = await import('puppeteer-core');
  return puppeteer.launch({ executablePath: 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', headless: true });
}

/** A signed-in browser context (separate cookies / storage per user). */
export async function session(browser, [identifier, password], { width = 1366, base = BASE } = {}) {
  const ctx = await browser.createBrowserContext();
  const page = await ctx.newPage();
  await page.setViewport({ width, height: 860 });
  page.on('pageerror', e => console.log(`  [${identifier} pageerror] ${e.message}`));
  await page.goto(`${base}/ar/auth/login`, { waitUntil: 'networkidle2' });
  await page.evaluate(() => [...document.querySelectorAll('button.link')].find(b => b.textContent.includes('كلمة المرور'))?.click());
  await page.waitForSelector('#identifier');
  await page.type('#identifier', identifier);
  await page.type('#password', password);
  for (let attempt = 0; ; attempt++) {
    await page.click('button[type="submit"]');
    const signedIn = await page.waitForFunction(() => !location.pathname.includes('/auth/'), { timeout: 10000 }).then(() => true, () => false);
    if (signedIn) break;
    if (attempt === 4) throw new Error(`browser login ${identifier} failed`);
    console.log('  (browser login not through — probably rate limited, waiting 60s)');
    await sleep(60000);
  }
  return { page, ctx };
}

export const texts = (page, selector) => page.$$eval(selector, els => els.map(e => e.textContent.trim()));

// ---------- Test image ----------

/** A 320×240 PNG (blue background, orange block), built without dependencies. */
export function testPng(width = 320, height = 240) {
  const crcTable = Array.from({ length: 256 }, (_, n) => {
    let c = n;
    for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1;
    return c >>> 0;
  });
  const crc = buf => { let c = 0xffffffff; for (const b of buf) c = crcTable[(c ^ b) & 0xff] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; };
  const chunk = (type, data) => {
    const len = Buffer.alloc(4); len.writeUInt32BE(data.length);
    const body = Buffer.concat([Buffer.from(type), data]);
    const sum = Buffer.alloc(4); sum.writeUInt32BE(crc(body));
    return Buffer.concat([len, body, sum]);
  };
  const header = Buffer.alloc(13);
  header.writeUInt32BE(width, 0); header.writeUInt32BE(height, 4);
  header[8] = 8; header[9] = 2; // 8-bit RGB
  const rows = [];
  for (let y = 0; y < height; y++) {
    const row = Buffer.alloc(1 + width * 3);
    for (let x = 0; x < width; x++) {
      const inBlock = x > width / 3 && x < (2 * width) / 3 && y > height / 3 && y < (2 * height) / 3;
      row.set(inBlock ? [255, 165, 0] : [80, 120, 200], 1 + x * 3);
    }
    rows.push(row);
  }
  return Buffer.concat([
    Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]),
    chunk('IHDR', header), chunk('IDAT', zlib.deflateSync(Buffer.concat(rows))), chunk('IEND', Buffer.alloc(0))
  ]);
}
