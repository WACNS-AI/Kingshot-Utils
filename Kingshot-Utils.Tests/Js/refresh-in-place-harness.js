// Runs site.js in a stub DOM and drives the refresh form: swap <main> in place, navigate when the answer asks to retry,
// and fall back to the plain form post when the request fails. Prints one JSON line per scenario.
const fs = require('fs'); const vm = require('vm');
const src = fs.readFileSync(process.argv[2], 'utf8').replace(/^﻿/, '');
const none = { forEach() {} };

async function run(fetchImpl, answer) {
  let submitHandler = null; const log = { assigned: null, plainSubmit: false, focused: false, scrolledTo: null };
  const mainAttrs = {};
  const main = { innerHTML: '<old>', querySelectorAll: () => none,
    setAttribute: (n, v) => { mainAttrs[n] = String(v); }, removeAttribute: n => { delete mainAttrs[n]; },
    querySelector: s => s === '[data-refresh-result]' ? { setAttribute() {}, focus() { log.focused = true; } } : null };
  const doc = {
    readyState: 'complete', documentElement: { lang: 'en' }, title: 'Old',
    querySelector: () => null, querySelectorAll: () => none,
    getElementById: id => id === 'main' ? main : null,
    addEventListener: (type, f) => { if (type === 'submit') submitHandler = f; },
  };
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
    querySelector: s => s.includes('retry-after') && answer.retry ? {} : null }); };
  const ctx = { window: win, document: doc, fetch: win.fetch, DOMParser: win.DOMParser, FormData: function () {},
    setTimeout: () => 0, setInterval: () => 0, Intl, Date, Math, parseInt, isNaN, String, Promise, console };
  vm.runInNewContext(src, ctx);
  let prevented = false;
  submitHandler({ target: form, preventDefault() { prevented = true; } });
  const busyLabelShown = button.textContent === 'Refreshing…' && button.disabled;
  const busyDuring = mainAttrs['aria-busy'] ?? null;
  await new Promise(r => setImmediate(r)); await new Promise(r => setImmediate(r));
  return { prevented, busyLabelShown, busyDuring, busyAfter: mainAttrs['aria-busy'] ?? null, main: main.innerHTML, title: doc.title, ...log };
}

const ok = html => () => Promise.resolve({ ok: true, redirected: true, url: '/players/1?refreshed=1', text: () => Promise.resolve(html) });
(async () => {
  const swapped = await run(ok('x'), { main: '<fresh>' });
  const retry = await run(ok('x'), { main: '<fresh>', retry: true });
  const failed = await run(() => Promise.reject(new Error('offline')), {});
  console.log(JSON.stringify({ swapped, retry, failed }));
  const pass = swapped.prevented && swapped.busyLabelShown && swapped.main === '<fresh>' && swapped.title === 'New'
    && swapped.assigned === null && !swapped.plainSubmit && swapped.focused && swapped.scrolledTo === 640
    && retry.main === '<old>' && retry.assigned === '/players/1?refreshed=1'
    && failed.plainSubmit && failed.assigned === null
    && swapped.busyDuring === 'true' && swapped.busyAfter === null && failed.busyDuring === 'true' && failed.busyAfter === null;
  process.exit(pass ? 0 : 1);
})();
