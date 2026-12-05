// A tab opened before a deploy swaps in content whose page names the same modules with a newer ?v=. Runs the core, the sort module
// and the refresh module in a stub DOM and checks: no second copy of a module the page already runs (not even core.js), exactly one
// tag for a module it lacks, and that a sort module that ran twice still wires a header once (a click toggles the direction each time).
const fs = require('fs'); const vm = require('vm');
const { bundle } = require('./module-bundle');
const root = process.argv[2];
const none = { forEach() {} };

function stubTable() {
  const rows = [3, 1, 2].map(n => ({ n, cells: [{ getAttribute: a => (a === 'data-value' ? String(n) : null), textContent: String(n) }] }));
  const body = { rows, appendChild(r) { rows.splice(rows.indexOf(r), 1); rows.push(r); } };
  const handlers = []; const attrs = {};
  const button = { addEventListener: (t, f) => { if (t === 'click') handlers.push(f); }, click() { handlers.slice().forEach(f => f()); } };
  const th = { cellIndex: 0, getAttribute: n => (n === 'data-sort' ? 'num' : attrs[n] ?? null), setAttribute: (n, v) => { attrs[n] = String(v); }, querySelector: s => (s === 'button' ? button : null) };
  const tAttrs = {};
  const table = { id: '', tBodies: [body], tHead: null, hasAttribute: n => n in tAttrs, setAttribute: (n, v) => { tAttrs[n] = String(v); },
    querySelectorAll: s => (s.includes('th[data-sort]') ? [th] : []) };
  return { table, rows, handlers, th, order: () => rows.map(r => r.n).join('') };
}

async function run() {
  const t = stubTable();
  const appended = []; const listeners = {};
  const pageScripts = [{ getAttribute: () => '/js/k/core.js?v=OLD' }, { getAttribute: () => '/js/features/sort.js?v=OLD' }, { getAttribute: () => '/js/features/refresh.js?v=OLD' }];
  const newScripts = [{ getAttribute: () => '/js/k/core.js?v=NEW' }, { getAttribute: () => '/js/features/sort.js?v=NEW' }, { getAttribute: () => '/js/features/refresh.js?v=NEW' },
    { getAttribute: () => '/js/features/countdown.js?v=NEW' }];
  const main = { innerHTML: '<old>', removeAttribute() {}, setAttribute() {}, querySelectorAll: () => none, querySelector: () => null };
  const doc = {
    readyState: 'complete', documentElement: { lang: 'en' }, title: 'Old', head: { appendChild: el => appended.push(el.src) },
    querySelector: () => null,
    querySelectorAll: s => (s === 'table[data-sortable]' ? [t.table] : s.startsWith('script') ? pageScripts : none),
    getElementById: id => (id === 'main' ? main : null), createElement: () => ({}),
    addEventListener: (type, f) => { (listeners[type] = listeners[type] || []).push(f); },
    dispatchEvent: ev => { for (const f of listeners[ev.type] || []) { try { f(ev); } catch (e) { /* as a browser does */ } } return true; },
  };
  const win = { location: { href: 'https://x.test/players/compare', origin: 'https://x.test', pathname: '/players/compare', search: '', reload() {}, assign() {} },
    sessionStorage: { getItem: () => null, setItem() {}, removeItem() {} }, scrollX: 0, scrollY: 0, scrollTo() {}, addEventListener() {}, fetch: undefined };
  win.DOMParser = function () { this.parseFromString = () => ({ title: 'New', getElementById: id => (id === 'main' ? { innerHTML: '<fresh>' } : null),
    querySelector: () => null, querySelectorAll: s => (s.startsWith('script') ? newScripts : []) }); };
  win.fetch = () => Promise.resolve({ ok: true, redirected: true, url: 'https://x.test/players/compare?refreshed=1', text: () => Promise.resolve('x') });
  let submit = null;
  const origAdd = doc.addEventListener; doc.addEventListener = (type, f) => { if (type === 'submit') submit = f; origAdd(type, f); };
  const ctx = { window: win, document: doc, fetch: win.fetch, DOMParser: win.DOMParser, FormData: function () {}, URL, CustomEvent: function (type, init) { this.type = type; this.detail = init && init.detail; },
    setTimeout: () => 0, setInterval: () => 0, clearTimeout() {}, Intl, Date, Math, parseInt, isNaN, String, Promise, console };
  // The page's modules, and the sort module a second time (a duplicate load).
  vm.runInNewContext(bundle(root, ['k/core.js', 'features/sort.js', 'features/refresh.js']), ctx);
  vm.runInNewContext(bundle(root, ['features/sort.js']), ctx);
  const handlersAfterLoads = t.handlers.length;

  const attrs = {};
  const form = { action: '/refresh', classList: { contains: c => c === 'data-status-form' }, getAttribute: n => attrs[n] ?? null, setAttribute: (n, v) => { attrs[n] = v; }, removeAttribute: n => { delete attrs[n]; },
    querySelector: () => ({ textContent: 'Refresh', disabled: false, classList: { add() {}, remove() {} }, getAttribute: () => null }), submit() {} };
  submit({ target: form, preventDefault() {} });
  for (let i = 0; i < 6; i++) await new Promise(r => setImmediate(r));
  // The swap announced new content; the sort module ran on it too, and must not have wired the table again.
  doc.dispatchEvent({ type: 'ks:swapped', detail: doc });

  const dirs = [];
  t.th.querySelector('button').click(); dirs.push(t.th.getAttribute('aria-sort') + ':' + t.order());
  t.th.querySelector('button').click(); dirs.push(t.th.getAttribute('aria-sort') + ':' + t.order());
  t.th.querySelector('button').click(); dirs.push(t.th.getAttribute('aria-sort') + ':' + t.order());
  return { appended, handlersAfterLoads, handlers: t.handlers.length, dirs };
}

run().then(r => {
  console.log(JSON.stringify(r));
  const pass = r.appended.length === 1 && r.appended[0] === 'https://x.test/js/features/countdown.js?v=NEW'
    && r.handlersAfterLoads === 1 && r.handlers === 1
    && r.dirs.join(',') === 'descending:321,ascending:123,descending:321';
  process.exit(pass ? 0 : 1);
});
