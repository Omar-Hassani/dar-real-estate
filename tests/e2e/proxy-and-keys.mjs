// Deployment checks against a running API:
//   MODE=proxy  → with ForwardedHeaders:Enabled, per-IP limits follow X-Forwarded-For (visitors are not lumped together)
//   MODE=link   → prints a signed chat-image URL (run again after an API restart with MODE=check URL=...)
//   MODE=check  → the URL from before the restart still opens (Data Protection keys persisted)
const API = process.env.API ?? 'http://localhost:5056';
const mode = process.env.MODE ?? 'proxy';
let failures = 0;
const ok = (cond, label, extra = '') => { console.log(`${cond ? 'PASS' : 'FAIL'}  ${label} ${extra}`); if (!cond) failures++; };

const login = (ip, password = 'wrong-password') => fetch(`${API}/api/v1/auth/login`, {
  method: 'POST',
  headers: { 'Content-Type': 'application/json', ...(ip ? { 'X-Forwarded-For': ip, 'X-Forwarded-Proto': 'https' } : {}) },
  body: JSON.stringify({ identifier: '0911000000', password })
}).then(r => r.status);

if (mode === 'proxy') {
  // The sign-in limit is 10 per minute per client IP.
  const distinct = [];
  for (let i = 1; i <= 12; i++) distinct.push(await login(`203.0.113.${i}`));
  ok(!distinct.includes(429), '12 visitors behind the proxy (different X-Forwarded-For): nobody throttled', distinct.join(','));

  const same = [];
  for (let i = 0; i < 12; i++) same.push(await login('198.51.100.7'));
  ok(same.slice(0, 10).every(s => s !== 429) && same.slice(10).every(s => s === 429), 'one visitor sending 12: the 11th is throttled', same.join(','));
}

if (mode === 'link' || mode === 'check') {
  if (mode === 'link') {
    const r = await fetch(`${API}/api/v1/auth/login`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ identifier: '0944111222', password: 'Passw0rd1' }) });
    const token = (await r.json()).data.accessToken;
    const auth = { Authorization: `Bearer ${token}` };
    const inbox = await (await fetch(`${API}/api/v1/conversations?limit=50`, { headers: auth })).json();
    let url = null;
    for (const c of inbox.data.items) {
      const page = await (await fetch(`${API}/api/v1/conversations/${c.id}/messages?limit=100`, { headers: auth })).json();
      url = page.data.items.find(m => m.attachment)?.attachment.url ?? null;
      if (url) break;
    }
    ok(!!url, 'found a chat image');
    const status = (await fetch(API + url)).status;
    ok(status === 200, 'signed image link opens', String(status));
    console.log(`URL=${url}`);
  } else {
    const status = (await fetch(API + process.env.URL)).status;
    ok(status === 200, 'link signed before the restart still opens after it (keys persisted)', String(status));
  }
}

console.log(failures ? `\n${failures} FAILED` : '\nALL PASSED');
process.exit(failures ? 1 : 0);
