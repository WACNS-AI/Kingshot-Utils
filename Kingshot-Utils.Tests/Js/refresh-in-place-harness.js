// Runs the site modules in a stub DOM and drives the refresh form: swap <main> in place, navigate when the answer asks to retry,
// and fall back to the plain form post when the request fails. Prints one JSON line per scenario.
const fs = require('fs'); const vm = require('vm');
const { bundle } = require('./module-bundle');
// argv[2] is the site's wwwroot/js folder; the modules a page with this feature loads, as the layout would.
const src = bundle(process.argv[2], ["k/core.js", "features/refresh.js"]);
const none = { forEach() {} };

async function run(fetchImpl, answer, opts = {}) {
  let submitHandler = null; const log = { assigned: null, plainSubmit: false, focused: false, scrolledTo: null };
  const mainAttrs = {}; const swappedRoots = []; const listeners = {};
  const main = { innerHTML: '<old>', querySelectorAll: () => none,
    setAttribute: (n, v) => { mainAttrs[n] = String(v); }, removeAttribute: n => { delete mainAttrs[n]; },
    querySelector: s => s === '[data-refresh-result]' ? { setAttribute() {}, focus() { log.focused = true; } } : null };
  const doc = {
    readyState: 'complete', documentElement: { lang: 'en' }, title: 'Old',
    querySelector: () => null, querySelectorAll: () => none,
    getElementById: id => id === 'main' ? main : null,
    addEventListener: (type, f) => { if (type === 'submit') submitHandler = f; (listeners[type] = listeners[type] || []).push(f); },
    // What a browser does: every listener of that type is called with the event; one that throws does not stop the others.
    dispatchEvent: ev => { for (const f of listeners[ev.type] || []) { try { f(ev); } catch (e) { /* the browser reports it */ } } return true; },
  };
  if (opts.noEvents) delete doc.dispatchEvent; // an environment that cannot announce a swap
  const attrs = {};
  const button = { textContent: 'Refresh', disabled: false, classList: { add() {}, remove() {} },
    getAttribute: n => n === 'data-busy-label' ? 'Refreshing…' : null };
  const form = { action: '/refresh', classList: { contains: c => c === 'data-status-form' },
    getAttribute: n => attrs[n] ?? null, setAttribute: (n, v) => { attrs[n] = v; }, removeAttribute: n => { delete attrs[n]; },
    querySelector: () => button, submit: () => { log.plainSubmit = true; } };
  const win = { location: { pathname: '/players/1', search: '', reload() {}, assign: u => { log.assigned = u; } },
    sessionStorage: { getItem: () => null, setItem() {}, removeItem() {} }, scrollX: 0, scrollY: 640,
    scrollTo: (x, y) => { log.scrolledTo = y; }, addEventListener() {} };
  win.fetch = fetchImpl;
  win.DOMParser = function () { this.parseFromString = () => ({
    title: 'New', getElementById: id => id === 'main' && answer.main ? { innerHTML: answer.main } : null,
    querySelector: s => s.includes('retry-after') && answer.retry ? {} : null,
    // the notices waiting in the answer: one that carries a fetching key is one the poller handles
    querySelectorAll: s => (!s.startsWith('script') && answer.keyed ? [{ getAttribute: n => (n === 'data-fetching-key' ? 'player:governor:1' : null) }] : []) }); };
  const ctx = { CustomEvent: opts.noEvents ? undefined : function (type, init) { this.type = type; this.detail = init && init.detail; }, window: win, document: doc, fetch: win.fetch, DOMParser: win.DOMParser, FormData: function () {}, URL,
    setTimeout: () => 0, setInterval: () => 0, Intl, Date, Math, parseInt, isNaN, String, Promise, console };
  vm.runInNewContext(src, ctx);
  doc.addEventListener('ks:swapped', ev => { swappedRoots.push(ev.detail); }); // the test's own listener, after the page's
  let prevented = false;
  submitHandler({ target: form, preventDefault() { prevented = true; } });
  const busyLabelShown = button.textContent === 'Refreshing…' && button.disabled;
  const busyDuring = mainAttrs['aria-busy'] ?? null;
  await new Promise(r => setImmediate(r)); await new Promise(r => setImmediate(r));
  return { prevented, busyLabelShown, busyDuring, busyAfter: mainAttrs['aria-busy'] ?? null, main: main.innerHTML, swapEvents: swappedRoots.length, swapRootIsMain: swappedRoots.length === 1 && swappedRoots[0] === main, title: doc.title, ...log };
}

const ok = html => () => Promise.resolve({ ok: true, redirected: true, url: '/players/1?refreshed=1', text: () => Promise.resolve(html) });
(async () => {
  const swapped = await run(ok('x'), { main: '<fresh>' });
  const retry = await run(ok('x'), { main: '<fresh>', retry: true });
  const failed = await run(() => Promise.reject(new Error('offline')), {});
  // A browser without event support still gets the swap, the scroll and the focus.
  // A response that wants to reload itself but whose waiting notice the poller handles is swapped in, not navigated to.
  const keyedRetry = await run(ok('x'), { main: '<fresh>', retry: true, keyed: true });
  const quiet = await run(ok('x'), { main: '<fresh>' }, { noEvents: true });
  console.log(JSON.stringify({ swapped, retry, failed, quiet, keyedRetry }));
  const pass = swapped.prevented && swapped.busyLabelShown && swapped.main === '<fresh>' && swapped.title === 'New'
    && swapped.assigned === null && !swapped.plainSubmit && swapped.focused && swapped.scrolledTo === 640
    && retry.main === '<old>' && retry.assigned === '/players/1?refreshed=1'
    && failed.plainSubmit && failed.assigned === null
    && swapped.swapEvents === 1 && swapped.swapRootIsMain && retry.swapEvents === 0 && failed.swapEvents === 0
    && keyedRetry.main === '<fresh>' && keyedRetry.assigned === null && !keyedRetry.plainSubmit && keyedRetry.focused && keyedRetry.swapEvents === 1
    && quiet.main === '<fresh>' && quiet.focused && quiet.scrolledTo === 640 && !quiet.plainSubmit && quiet.swapEvents === 0
    && swapped.busyDuring === 'true' && swapped.busyAfter === null && failed.busyDuring === 'true' && failed.busyAfter === null;
  process.exit(pass ? 0 : 1);
})();
