// Runs js/k/reveal.js in a stub DOM with a fake clock and a fake IntersectionObserver, for one scenario named on the command line.
// Prints a JSON result; the C# test asserts on it.
const vm = require('vm');
const { bundle } = require('./module-bundle');
const src = bundle(process.argv[2], ['k/reveal.js']);
const scenario = process.argv[3];

function run({ text, kind = 'count', inTable = false, reduced = false, noObserver = false }) {
  let now = 0; const frames = []; const observers = [];
  const attrs = { 'data-reveal': kind };
  const inner = { textContent: text, writes: [text], querySelector: () => null };
  Object.defineProperty(inner, 'text', { get() { return this.textContent; } });
  let current = text;
  Object.defineProperty(inner, 'textContent', { get() { return current; }, set(v) { current = v; inner.writes.push(v); } });
  const lines = [{ attrs: {}, setAttribute(k, v) { this.attrs[k] = v; } }];
  const el = {
    getAttribute: k => (k in attrs ? attrs[k] : null), setAttribute: (k, v) => { attrs[k] = v; }, hasAttribute: k => k in attrs,
    closest: s => (s === 'table' && inTable ? {} : null),
    querySelector: s => (s === '[dir]' ? inner : null), querySelectorAll: s => (s.includes('polyline') ? lines : []),
  };
  const doc = { readyState: 'complete', querySelectorAll: s => (s === '[data-reveal]' ? [el] : []), addEventListener() {} };
  class IO { constructor(cb, o) { this.cb = cb; this.o = o; observers.push(this); this.watched = []; } observe(t) { this.watched.push(t); } unobserve(t) { this.watched = this.watched.filter(x => x !== t); } }
  const ctx = {
    document: doc, performance: { now: () => now }, requestAnimationFrame: f => { frames.push(f); return frames.length; },
    matchMedia: q => ({ matches: reduced && q.includes('reduced-motion') }), IntersectionObserver: noObserver ? undefined : IO,
    Number, Math, RegExp, Array, String, console,
  };
  vm.runInNewContext(src, ctx);
  const io = observers[0];
  const intersect = () => io && io.cb(io.watched.length ? [{ isIntersecting: true, target: el }] : []);
  // Plays the frames at 16 ms steps until none are left (at most 100 steps); returns the elapsed fake time.
  const play = () => { let n = 0; while (frames.length && n++ < 100) { now += 16; frames.splice(0).forEach(f => f(now)); } return now; };
  return { el, inner, lines, attrs, io, observers, intersect, play, texts: () => inner.writes, state: () => attrs['data-reveal-state'] };
}

const out = {};
const finalFor = t => { const r = run({ text: t }); r.intersect(); const elapsed = r.play(); return { final: r.inner.textContent, first: r.texts()[1], elapsed, writes: r.texts().length }; };
switch (scenario) {
  case 'final': out.cases = ['1,234,567', '12.5K', '١٬٢٣٤٬٥٦٧', '+٣٫٥ مليون', '1.03B', '#4', '948M pts'].map(t => ({ text: t, ...finalFor(t) })); break;
  case 'table': { const r = run({ text: '1,234', inTable: true }); out.observed = r.observers.length; out.writes = r.texts().length; break; }
  case 'reduced': { const r = run({ text: '1,234' }); const d = run({ text: '1,234', kind: 'draw', reduced: true }); const c = run({ text: '1,234', reduced: true }); out.observers = c.observers.length; out.writes = c.texts().length; out.drawState = d.state() || null; out.drawObservers = d.observers.length; out.normal = r.observers.length; break; }
  case 'once': { const r = run({ text: '1,234,567' }); r.intersect(); r.play(); const n = r.texts().length; r.intersect(); r.intersect(); r.play(); out.before = n; out.after = r.texts().length; out.threshold = r.io.o.threshold; out.watched = r.io.watched.length; break; }
  case 'draw': { const r = run({ text: '', kind: 'draw' }); out.armed = r.state(); out.pathLength = r.lines[0].attrs.pathLength; r.intersect(); out.running = r.state(); break; }
  default: throw new Error('unknown scenario ' + scenario);
}
console.log(JSON.stringify(out));
