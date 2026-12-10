// Runs js/k/strip.js in a stub DOM: a recent dismissal hides the strip, an old one or a future one does not, dismissal 0 has no x,
// the x stores the time and hides the strip, and storage that throws changes nothing. Prints one JSON line; exit code 0 on pass.
const vm = require('vm');
const { bundle } = require('./module-bundle');
const src = bundle(process.argv[2], ['k/strip.js']);
const HOUR = 3600 * 1000;
const now = Date.now();

function run({ stored = null, hours = '24', throwStorage = false, withButton = true }) {
  const store = { [ 'ks_strip_hidden' ]: stored };
  const button = { listeners: {}, addEventListener(type, fn) { this.listeners[type] = fn; } };
  const strip = {
    hidden: false,
    attrs: { 'data-dismiss-hours': hours },
    getAttribute(n) { return n in this.attrs ? this.attrs[n] : null; },
    querySelector(sel) { return withButton && sel === '[data-day-strip-dismiss]' ? button : null; },
  };
  const localStorage = throwStorage
    ? { get getItem() { throw new Error('denied'); }, setItem() { throw new Error('denied'); } }
    : { getItem: (k) => (k in store ? store[k] : null), setItem: (k, v) => { store[k] = String(v); } };
  const ctx = {
    window: { localStorage },
    document: { querySelectorAll: (sel) => (sel === '[data-day-strip]' ? [strip] : []) },
    Date,
    Number,
    String,
    Math,
    Object,
  };
  vm.runInNewContext(src, ctx);
  return { strip, button, store };
}

const out = {};
out.recentHidden = run({ stored: String(Math.floor((now - 1 * HOUR) / 1000)) }).strip.hidden;
out.expiredShown = !run({ stored: String(Math.floor((now - 25 * HOUR) / 1000)) }).strip.hidden;
out.futureShown = !run({ stored: String(Math.floor((now + HOUR) / 1000)) }).strip.hidden;
out.zeroHoursNeverHides = !run({ stored: String(Math.floor(now / 1000)), hours: '0', withButton: false }).strip.hidden;
const clicked = run({});
clicked.button.listeners.click();
out.clickHides = clicked.strip.hidden;
out.clickStoresNow = Math.abs(Number(clicked.store.ks_strip_hidden) * 1000 - now) < 5000;
out.throwingStorageShows = !run({ throwStorage: true }).strip.hidden;
out.noButtonWhenZero = run({ hours: '0', withButton: false }).strip.hidden === false;

const failed = Object.entries(out).filter(([, v]) => v !== true).map(([k]) => k);
console.log(JSON.stringify(out));
process.exit(failed.length === 0 ? 0 : 1);
