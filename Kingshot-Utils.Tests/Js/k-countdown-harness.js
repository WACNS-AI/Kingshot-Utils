// Runs js/k/countdown.js in a stub DOM with a clock the harness moves. argv[2] = wwwroot/js folder, argv[3] = scenario:
//   roll      only the digit that changed rolls; the next tick is due at the next minute (or second)
//   reduced   prefers-reduced-motion: the digit's text is swapped, nothing rolls
//   zero      reaching zero reloads once; a countdown that loaded at zero does not reload
// Prints one JSON line of what was observed; exit code 0 when every expectation holds.
const vm = require('vm');
const { bundle } = require('./module-bundle');
const [, , jsRoot, scenario] = process.argv;
const src = bundle(jsRoot, ['k/countdown.js']);

class El {
  constructor(tag) { this.tag = tag; this.children = []; this.attrs = {}; this.className = ''; this._text = ''; this.listeners = {}; }
  get textContent() { return this.children.length ? this.children.map(c => c.textContent).join('') : this._text; }
  set textContent(v) { this.children = []; this._text = String(v); }
  appendChild(c) { this.children.push(c); this._text = ''; return c; }
  removeChild(c) { this.children = this.children.filter(x => x !== c); return c; }
  setAttribute(k, v) { this.attrs[k] = String(v); }
  getAttribute(k) { return k in this.attrs ? this.attrs[k] : null; }
  removeAttribute(k) { delete this.attrs[k]; }
  addEventListener(type, fn) { (this.listeners[type] ||= []).push(fn); }
  fire(type) { (this.listeners[type] || []).splice(0).forEach(f => f()); }
}

const start = Date.parse('2026-12-05T12:00:00Z');
let now = start;
class FakeDate extends Date { static now() { return now; } }

function countdown(target, units) {
  const t = new El('time');
  t.attrs = { datetime: new Date(target).toISOString(), 'data-label': 'Ends in', 'data-sep': ', ' };
  const vals = units.map(([k, name, text]) => { const v = new El('b'); v.attrs['data-k-cd-val'] = k; v._text = text; return v; });
  const names = units.map(([k, name]) => { const n = new El('small'); n._text = name; return n; });
  const sr = new El('span');
  t.querySelectorAll = (s) => (s === '[data-k-cd-val]' ? vals : s === '[data-k-cd-unit]' ? names : []);
  t.querySelector = (s) => (s === '[data-k-cd-sr]' ? sr : null);
  t.vals = vals; t.sr = sr;
  return t;
}

const reduced = scenario !== 'roll'; // the zero scenario does not need the rolls
let live = [];
let timeouts = []; // [delay, fn] in the order set; the last one is the pending tick
let reloads = 0;
const store = {};
const listeners = {};
const doc = {
  hidden: false,
  createElement: (tag) => new El(tag),
  querySelectorAll: (s) => (s === 'time[data-k-countdown][datetime]' ? live : []),
  addEventListener: (t, f) => { (listeners[t] ||= []).push(f); },
};
const win = {
  location: { pathname: '/event', search: '', reload() { reloads++; } },
  sessionStorage: { getItem: k => (k in store ? store[k] : null), setItem: (k, v) => { store[k] = v; } },
  matchMedia: () => ({ matches: reduced }),
  addEventListener() {},
};
const ctx = { window: win, document: doc, Date: FakeDate, Math, isNaN, String, Number, WeakMap, Array,
  setTimeout: (f, d) => { timeouts.push([d, f]); return timeouts.length; }, clearTimeout() {}, console };

function load(elements) { live = elements; vm.runInNewContext(src, ctx); }
function advance(ms) { now += ms; const [, fn] = timeouts[timeouts.length - 1]; fn(); }
const pendingDelay = () => timeouts[timeouts.length - 1][0];
const cellsOf = (t, i) => t.vals[i].children; // the digit cells of tile i
const rolling = (cell) => cell.children[0].getAttribute('data-roll') !== null;
const faces = (cell) => cell.children[0].children.map(c => c.textContent);

const out = {};
let ok = true;
const expect = (name, cond) => { out[name] = !!cond; if (!cond) ok = false; };

if (scenario === 'roll' || scenario === 'reduced') {
  // 4 h 31 m 30 s left: tiles 00 / 04 / 31 (+ seconds in the second countdown).
  const target = start + (4 * 3600 + 31 * 60 + 30) * 1000;
  const t = countdown(target, [['d', 'Days', '00'], ['h', 'Hours', '04'], ['m', 'Minutes', '31']]);
  load([t]);
  expect('digitsUpgraded', cellsOf(t, 2).length === 2 && faces(cellsOf(t, 2)[1]).join() === '1');
  expect('nextTickAtTheMinute', pendingDelay() >= 30000 && pendingDelay() <= 30050);
  expect('srLine', t.sr.textContent === 'Ends in: Days 0, Hours 4, Minutes 31');
  advance(31000); // 4 h 30 m 59 s left: 31 -> 30, only the last digit changes
  const [tens, units] = cellsOf(t, 2);
  if (scenario === 'roll') {
    expect('changedDigitRolls', rolling(units) && faces(units).join() === '1,0');
    expect('sameDigitStill', !rolling(tens) && faces(tens).join() === '3');
    expect('otherTilesStill', cellsOf(t, 1).every(c => !rolling(c)) && cellsOf(t, 0).every(c => !rolling(c)));
    units.children[0].fire('animationend');
    expect('rollCollapses', !rolling(units) && faces(units).join() === '0');
    expect('srUpdated', t.sr.textContent === 'Ends in: Days 0, Hours 4, Minutes 30');
  } else {
    expect('swappedNotRolled', !rolling(units) && faces(units).join() === '0' && t.vals[2].textContent === '30');
  }
  const s = countdown(start + 90 * 1000, [['m', 'Minutes', '01'], ['s', 'Seconds', '30']]);
  timeouts = []; load([s]);
  expect('secondsTickEverySecond', pendingDelay() >= 1 && pendingDelay() <= 1005);
} else if (scenario === 'zero') {
  const t = countdown(start + 10000, [['m', 'Minutes', '00'], ['s', 'Seconds', '10']]);
  load([t]);
  advance(5000);
  expect('noReloadBeforeZero', reloads === 0);
  advance(6000);
  expect('reloadsAtZero', reloads === 1 && t.vals[1].textContent === '00');
  advance(1000);
  expect('reloadsOnlyOnce', reloads === 1);
  // After the reload the page still shows a past target: it stays at zero and does not reload again.
  reloads = 0; timeouts = []; load([countdown(start + 10000, [['m', 'Minutes', '00'], ['s', 'Seconds', '00']])]);
  expect('loadedAtZeroDoesNotReload', reloads === 0);
}
console.log(JSON.stringify(out));
process.exit(ok ? 0 : 1);
