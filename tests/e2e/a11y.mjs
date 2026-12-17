// Accessibility check (axe-core, WCAG 2.1 AA) of pages in light or dark theme, optionally signed in.
//   BASE=http://localhost:4200 THEME=dark LOGIN=0955222333:Passw0rd1 PAGES="ar,ar/dashboard/messages" node a11y.mjs
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import puppeteer from 'puppeteer-core';

const BASE = process.env.BASE ?? 'http://localhost:4200';
const THEME = process.env.THEME ?? 'light';
const PAGES = (process.env.PAGES ?? 'ar,en').split(',').map(p => p.trim()).filter(Boolean);
const axeSource = readFileSync(createRequire(import.meta.url).resolve('axe-core/axe.min.js'), 'utf8');

const browser = await puppeteer.launch({ executablePath: 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', headless: true });
const page = await browser.newPage();
await page.setViewport({ width: 1366, height: 900 });
await page.emulateMediaFeatures([{ name: 'prefers-color-scheme', value: THEME }]);

if (process.env.LOGIN) {
  const [id, pw] = process.env.LOGIN.split(':');
  await page.goto(`${BASE}/ar/auth/login`, { waitUntil: 'networkidle2' });
  await page.evaluate(() => [...document.querySelectorAll('button.link')].find(b => b.textContent.includes('كلمة المرور'))?.click());
  await page.waitForSelector('#identifier');
  await page.type('#identifier', id);
  await page.type('#password', pw);
  await page.click('button[type="submit"]');
  await page.waitForFunction(() => !location.pathname.includes('/auth/'));
}

const totals = {};
let failed = false;
for (const p of PAGES) {
  await page.goto(`${BASE}/${p}`, { waitUntil: 'networkidle2', timeout: 60000 });
  await page.evaluate(theme => document.documentElement.setAttribute('data-theme', theme), THEME);
  await new Promise(r => setTimeout(r, 800));
  await page.evaluate(axeSource);
  const result = await page.evaluate(() => window.axe.run(document, { runOnly: { type: 'tag', values: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa'] } }));
  console.log(`== ${p}: ${result.violations.length} violation types`);
  for (const v of result.violations) {
    failed = true;
    totals[v.id] = (totals[v.id] ?? 0) + v.nodes.length;
    console.log(`  [${v.impact}] ${v.id} ×${v.nodes.length} → ${v.nodes[0].target.join(' ')}`);
    console.log(`      ${v.nodes[0].html.slice(0, 160)}`);
    console.log(`      ${v.nodes[0].failureSummary?.replace(/\n/g, ' | ').slice(0, 200)}`);
  }
}
console.log('TOTALS', JSON.stringify(totals));
await browser.close();
process.exit(failed ? 1 : 0);
