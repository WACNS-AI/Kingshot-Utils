// Runs the site modules in a stub DOM and clicks a [data-copy] button: the clipboard API first, the textarea + execCommand
// fallback when it is missing or refuses, and a spoken result in #copy-status either way. Prints one JSON line.
const fs = require('fs'); const vm = require('vm');
const { bundle } = require('./module-bundle');
// argv[2] is the site's wwwroot/js folder; the modules a page with this feature loads, as the layout would.
const src = bundle(process.argv[2], ["k/core.js"]);
const none = { forEach() {} };

async function run({ clipboard, execResult }) {
  let clickHandler = null;
  const log = { written: null, execCommand: null, textareaValue: null, removed: false };
  const status = { textContent: '', getAttribute: n => ({ 'data-copied': 'Copied', 'data-copy-failed': 'Could not copy' })[n] ?? null };
  const buttonAttrs = {};
  const button = {
    getAttribute: n => (n === 'data-copy' ? '183828662' : buttonAttrs[n] ?? null),
    setAttribute: (n, v) => { buttonAttrs[n] = String(v); }, removeAttribute: n => { delete buttonAttrs[n]; },
  };
  const textarea = { value: '', style: {}, setAttribute() {}, select() {}, focus() {} };
  const body = { appendChild: () => {}, removeChild: () => { log.removed = true; } };
  const doc = {
    readyState: 'complete', documentElement: { lang: 'en' }, body,
    querySelector: () => null, querySelectorAll: () => none,
    getElementById: id => (id === 'copy-status' ? status : null),
    addEventListener: (type, f) => { if (type === 'click') clickHandler = f; },
    createElement: () => textarea,
    execCommand: cmd => { log.execCommand = cmd; log.textareaValue = textarea.value; return execResult; },
  };
  const nav = { language: 'en' };
  if (clipboard === 'ok') nav.clipboard = { writeText: t => { log.written = t; return Promise.resolve(); } };
  if (clipboard === 'rejects') nav.clipboard = { writeText: () => Promise.reject(new Error('denied')) };
  const win = { location: { pathname: '/', search: '' }, sessionStorage: { getItem: () => null, setItem() {}, removeItem() {} }, navigator: nav, addEventListener() {} };
  const ctx = { window: win, document: doc, navigator: nav, setTimeout: () => 0, setInterval: () => 0, clearTimeout() {},
    Intl, Date, Math, parseInt, isNaN, String, Promise, console };
  vm.runInNewContext(src, ctx);
  clickHandler({ target: { closest: s => (s === '[data-copy]' ? button : null) }, preventDefault() {} });
  await new Promise(r => setImmediate(r)); await new Promise(r => setImmediate(r));
  return { ...log, status: status.textContent, marked: 'data-copied' in buttonAttrs };
}

(async () => {
  const api = await run({ clipboard: 'ok', execResult: false });
  const fallback = await run({ clipboard: 'none', execResult: true });
  const failed = await run({ clipboard: 'rejects', execResult: false });
  console.log(JSON.stringify({ api, fallback, failed }));
  const pass = api.written === '183828662' && api.status === 'Copied' && api.marked && api.execCommand === null
    && fallback.execCommand === 'copy' && fallback.textareaValue === '183828662' && fallback.removed && fallback.status === 'Copied'
    && failed.status === 'Could not copy' && !failed.marked;
  process.exit(pass ? 0 : 1);
})();
