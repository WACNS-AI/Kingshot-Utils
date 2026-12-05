// Runs the site modules in a stub DOM holding one select[data-autosubmit] and replays input sequences against it.
// A change made with the pointer (or a native picker, which sends no keys) submits at once. A change made with the
// arrow keys does not: it shows the form's Change button, and Enter on the select submits.
const fs = require('fs'); const vm = require('vm');
const { bundle } = require('./module-bundle');
// argv[2] is the site's wwwroot/js folder; the modules a page with this feature loads, as the layout would.
const src = bundle(process.argv[2], ["k/core.js"]);

function load() {
  const listeners = {};
  const state = { submits: 0 };
  const button = { attrs: {}, setAttribute(k, v) { this.attrs[k] = String(v); }, hasAttribute(k) { return k in this.attrs; } };
  const form = { requestSubmit() { state.submits++; }, querySelector: s => (s.includes('data-autosubmit-go') ? button : null) };
  const select = { form, addEventListener(t, f) { (listeners[t] = listeners[t] || []).push(f); } };
  const doc = {
    readyState: 'complete', documentElement: { lang: 'en' },
    querySelector: () => null,
    querySelectorAll: s => (s.includes('select[data-autosubmit]') ? [select] : []),
    getElementById: () => null, addEventListener: () => {},
  };
  const win = { location: { pathname: '/', search: '' }, sessionStorage: { getItem: () => null, setItem() {}, removeItem() {} }, addEventListener() {} };
  const ctx = { window: win, document: doc, setTimeout: () => 0, setInterval: () => 0, Intl, Date, Math, parseInt, isNaN, String, Object, Array, navigator: { language: 'en' }, console };
  vm.runInNewContext(src, ctx);
  const fire = (type, ev) => (listeners[type] || []).forEach(f => f(Object.assign({ type, preventDefault() { this.prevented = true; } }, ev || {})));
  return { fire, state, button };
}

const results = {};
let ok = true;
function check(name, steps, wantSubmits, wantShown) {
  const page = load();
  steps.forEach(([type, ev]) => page.fire(type, ev));
  const shown = page.button.hasAttribute('data-shown');
  results[name] = { submits: page.state.submits, shown };
  if (page.state.submits !== wantSubmits || shown !== wantShown) ok = false;
}

check('arrowKeysOnly', [['keydown', { key: 'ArrowDown' }], ['change']], 0, true);
check('arrowKeysThenEnter', [['keydown', { key: 'ArrowDown' }], ['change'], ['keydown', { key: 'Enter' }]], 1, true);
check('arrowKeysThenTab', [['keydown', { key: 'ArrowDown' }], ['change'], ['keydown', { key: 'Tab' }]], 0, true);
check('enterWithoutChange', [['keydown', { key: 'Enter' }]], 0, false);
check('pointer', [['pointerdown'], ['change']], 1, false);
check('keysThenPointer', [['keydown', { key: 'ArrowDown' }], ['pointerdown'], ['change']], 1, false);
check('nativePicker', [['change']], 1, false);

console.log(JSON.stringify(results));
process.exit(ok ? 0 : 1);
