// Runs js/features/schedule.js in a stub DOM and drives its soft refresh by hand (timers are captured and fired by the test, fetch is
// scripted). Scenarios: a refresh swaps the fragment in and announces ks:swapped; a fold the reader had open stays open; the same
// fragment twice is swapped once; a hidden tab or a failed fetch changes nothing and tries again; 0 seconds starts nothing.
// Prints one JSON line; exit code 0 on pass.
const vm = require('vm');
const { bundle } = require('./module-bundle');
const src = bundle(process.argv[2], ['features/schedule.js']);
const flush = async () => { for (let i = 0; i < 8; i++) await new Promise((r) => setImmediate(r)); };

function build(seconds) {
  const log = { timers: [], fetched: [], swapped: 0, writes: 0, scrolled: [] };
  const folds = { 'sch-earlier': { id: 'sch-earlier', tagName: 'DETAILS', open: false }, 'sch-other': { id: 'sch-other', tagName: 'DETAILS', open: false } };
  const attrs = { 'data-refresh-seconds': String(seconds), 'data-schedule-src': '/schedule/fragment?view=now' };
  const box = {
    getAttribute: (n) => (n in attrs ? attrs[n] : null),
    querySelectorAll: (s) => (s === 'details[open][id]' ? Object.values(folds).filter((d) => d.open) : []),
    _html: '<ul>old</ul>',
  };
  Object.defineProperty(box, 'innerHTML', { get() { return this._html; }, set(v) { this._html = v; log.writes++; } });
  folds['sch-earlier'].open = true; // the reader opened it
  const state = { hidden: false, answers: [], failNext: false };
  const doc = {
    get hidden() { return state.hidden; },
    querySelector: (s) => (s === '[data-schedule-list]' ? box : null),
    getElementById: (id) => folds[id] || null,
    dispatchEvent: (e) => { if (e.type === 'ks:swapped') log.swapped++; return true; },
  };
  const win = {
    ksStarted: {},
    scrollX: 0, scrollY: 120,
    scrollTo: (x, y) => log.scrolled.push([x, y]),
    fetch: (url) => {
      log.fetched.push(url);
      if (state.failNext) { state.failNext = false; return Promise.reject(new Error('offline')); }
      const html = state.answers.length ? state.answers.shift() : '<ul>same</ul>';
      return Promise.resolve({ ok: true, text: () => Promise.resolve(html) });
    },
    setTimeout: (fn, ms) => { log.timers.push({ fn, ms }); return log.timers.length; },
  };
  win.window = win;
  const ctx = { window: win, fetch: (...args) => win.fetch(...args), document: doc, CustomEvent: class { constructor(type, init) { this.type = type; this.detail = init && init.detail; } }, Promise, parseInt, Array, Object, Error };
  vm.runInNewContext(src, ctx);
  return { log, state, box, folds, fire: async () => { const t = log.timers.shift(); if (t) t.fn(); await flush(); } };
}

const out = {};
const a = build(60);
out.firstDelay = a.log.timers[0] && a.log.timers[0].ms;
a.state.answers = ['<ul>new</ul>', '<ul>new</ul>'];
(async () => {
  await a.fire();
  out.swappedHtml = a.box.innerHTML;
  out.swappedEvents = a.log.swapped;
  out.openKept = a.folds['sch-earlier'].open && !a.folds['sch-other'].open;
  out.scrollKept = JSON.stringify(a.log.scrolled[0]);
  out.nextDelay = a.log.timers[0] && a.log.timers[0].ms;
  await a.fire(); // same html again
  out.writesAfterSame = a.log.writes;

  const h = build(60);
  h.state.hidden = true;
  await h.fire();
  out.hiddenFetches = h.log.fetched.length;
  out.hiddenRetries = h.log.timers.length;

  const f = build(60);
  f.state.failNext = true;
  await f.fire();
  out.failedWrites = f.log.writes;
  out.failedRetries = f.log.timers.length;

  const z = build(0);
  out.zeroTimers = z.log.timers.length;
  console.log(JSON.stringify(out));
})();
