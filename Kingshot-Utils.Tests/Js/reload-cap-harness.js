// Runs site.js in a stub DOM and counts automatic reloads for one URL across simulated page loads.
const fs = require('fs'); const vm = require('vm');
const src = fs.readFileSync(process.argv[2], 'utf8').replace(/^\uFEFF/, '');
const store = {};
function load(pending) {
  let reloaded = false, timers = [];
  const doc = {
    readyState: 'complete', documentElement: { lang: 'en' },
    querySelector: s => (s.includes('retry-after') && pending) ? { getAttribute: () => '5' } : null,
    querySelectorAll: () => ({ forEach() {} }), getElementById: () => null, addEventListener: () => {},
  };
  const win = { location: { pathname: '/players/1', search: '', reload: () => { reloaded = true; } },
    sessionStorage: { getItem: k => (k in store ? store[k] : null), setItem: (k, v) => { store[k] = String(v); }, removeItem: k => { delete store[k]; } } };
  const ctx = { window: win, document: doc, setTimeout: f => timers.push(f), setInterval: () => 0, Intl, Date, Math, parseInt, isNaN, String, navigator: { language: 'en' }, console };
  ctx.window.document = doc; ctx.self = win;
  try { vm.runInNewContext(src, ctx); } catch (e) { console.error('script error', e.message); }
  timers.forEach(f => f());
  return reloaded;
}
let n = 0; for (let i = 0; i < 20; i++) { if (load(true)) n++; else break; }
const afterReset = (load(false), load(true));
console.log(JSON.stringify({ reloadsBeforeStop: n, reloadsAgainAfterNonPendingPage: afterReset }));
process.exit(n === 12 && afterReset ? 0 : 1);
