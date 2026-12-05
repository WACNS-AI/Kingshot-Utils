// Runs the site modules in a stub DOM and counts automatic reloads for one URL across simulated page loads.
// Each pending load also carries the Pending notice (_ApiProblem.cshtml) so the stalled state after the cap can be checked.
const fs = require('fs'); const vm = require('vm');
const { bundle } = require('./module-bundle');
// argv[2] is the site's wwwroot/js folder; the modules a page with this feature loads, as the layout would.
const src = bundle(process.argv[2], ["k/core.js"]);
const store = {};
const reloadKey = 'ks-auto-reload:/players/1';
function pendingNotice() {
  const text = { textContent: 'The page will refresh by itself in a few seconds.' };
  const button = { hidden: true, handlers: {}, addEventListener(type, fn) { this.handlers[type] = fn; } };
  return {
    text, button,
    getAttribute: name => (name === 'data-stalled-text' ? 'STALLED' : null),
    querySelector: s => (s === '.notice-text' ? text : s === '[data-reload]' ? button : null),
  };
}
function load(pending) {
  let reloaded = false, timers = [];
  const notice = pending ? pendingNotice() : null;
  const doc = {
    readyState: 'complete', documentElement: { lang: 'en' },
    querySelector: s => (s.includes('retry-after') && pending) ? { getAttribute: () => '5' }
      : (s === '[data-problem="Pending"]' ? notice : null),
    querySelectorAll: () => ({ forEach() {} }), getElementById: () => null, addEventListener: () => {},
  };
  const win = { location: { pathname: '/players/1', search: '', reload: () => { reloaded = true; } },
    sessionStorage: { getItem: k => (k in store ? store[k] : null), setItem: (k, v) => { store[k] = String(v); }, removeItem: k => { delete store[k]; } }, addEventListener() {} };
  const ctx = { window: win, document: doc, setTimeout: f => timers.push(f), setInterval: () => 0, Intl, Date, Math, parseInt, isNaN, String, navigator: { language: 'en' }, console };
  ctx.window.document = doc; ctx.self = win;
  try { vm.runInNewContext(src, ctx); } catch (e) { console.error('script error', e.message); }
  timers.forEach(f => f());
  return { reloaded, notice, wasReloaded: () => reloaded };
}
let n = 0, stalled = null;
for (let i = 0; i < 20; i++) { const r = load(true); if (r.reloaded) n++; else { stalled = r; break; } }
const result = { reloadsBeforeStop: n };
if (stalled) {
  result.stalledTextShown = stalled.notice.text.textContent === 'STALLED';
  result.reloadButtonVisible = stalled.notice.button.hidden === false;
  const click = stalled.notice.button.handlers.click;
  if (click) click({ preventDefault() {} });
  result.countAfterClick = reloadKey in store ? store[reloadKey] : null;
  result.reloadedAfterClick = stalled.wasReloaded();
}
// A page under the cap keeps the usual sentence and no button.
const early = (load(false), load(true));
result.reloadsAgainAfterNonPendingPage = early.reloaded;
result.earlyTextUnchanged = early.notice.text.textContent !== 'STALLED' && early.notice.button.hidden === true;
console.log(JSON.stringify(result));
process.exit(n === 12 && early.reloaded ? 0 : 1);
