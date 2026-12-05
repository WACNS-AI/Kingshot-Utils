// Runs js/k/reveal.js in a stub DOM with a fake clock, fake timers, fake window events and a fake IntersectionObserver, for one
// scenario named on the command line. Prints a JSON result; the C# test asserts on it.
const vm = require('vm');
const { bundle } = require('./module-bundle');
const src = bundle(process.argv[2], ['k/reveal.js']);
const scenario = process.argv[3];

function run({ text, kind = 'count', inTable = false, reduced = false, noObserver = false, top = 100, height = 40, ms = '600ms' }) {
  let now = 0; const frames = []; const observers = []; const timers = []; const winEvents = {}; const docEvents = {};
  const attrs = { 'data-reveal': kind };
  const innerAttrs = {};
  let current = text; const writes = [text];
  const inner = {
    get textContent() { return current; }, set textContent(v) { current = v; writes.push(v); },
    setAttribute(k, v) { innerAttrs[k] = v; }, removeAttribute(k) { delete innerAttrs[k]; }, getAttribute: k => (k in innerAttrs ? innerAttrs[k] : null),
    after(n) { siblings.push(n); },
  };
  const siblings = [];
  const mkLine = () => ({ attrs: {}, setAttribute(k, v) { this.attrs[k] = v; }, removeAttribute(k) { delete this.attrs[k]; } });
  const lines = [mkLine()];
  const rect = { top, height, bottom: top + height };
  const el = {
    getAttribute: k => (k in attrs ? attrs[k] : null), setAttribute: (k, v) => { attrs[k] = v; }, removeAttribute: k => { delete attrs[k]; },
    hasAttribute: k => k in attrs, matches: () => false, closest: s => (s === 'table' && inTable ? {} : null),
    getBoundingClientRect: () => rect,
    querySelector: s => (s === ':scope > span[dir]' ? (kind === 'count' ? inner : null) : null),
    querySelectorAll: s => (s.includes('data-reveal-line') ? lines : []),
  };
  const doc = {
    readyState: 'complete', hidden: false, documentElement: { clientHeight: 800 },
    createElement: () => { const sr = { className: '', textContent: '', removed: false, remove() { this.removed = true; } }; return sr; },
    querySelectorAll: s => (s === '[data-reveal]' ? [el] : []),
    addEventListener: (t, f) => { (docEvents[t] = docEvents[t] || []).push(f); },
  };
  class IO { constructor(cb, o) { this.cb = cb; this.o = o; observers.push(this); this.watched = []; } observe(t) { this.watched.push(t); } unobserve(t) { this.watched = this.watched.filter(x => x !== t); } }
  const ctx = {
    document: doc, window: { innerHeight: 800 }, performance: { now: () => now },
    requestAnimationFrame: f => { frames.push(f); return frames.length; },
    setTimeout: (f, d) => { timers.push({ f, d }); return timers.length; },
    addEventListener: (t, f) => { (winEvents[t] = winEvents[t] || []).push(f); },
    getComputedStyle: () => ({ getPropertyValue: k => (k === '--k-reveal-ms' ? ms : '') }),
    matchMedia: q => ({ matches: reduced && q.includes('reduced-motion') }), IntersectionObserver: noObserver ? undefined : IO,
    Number, Math, RegExp, Array, String, Map, parseFloat, Set, console,
  };
  vm.runInNewContext(src, ctx);
  const io = observers[0];
  const intersect = () => io && io.watched.length && io.cb([{ isIntersecting: true, intersectionRatio: 1, intersectionRect: { height }, target: el }]);
  const play = () => { let n = 0; while (frames.length && n++ < 100) { now += 16; frames.splice(0).forEach(f => f(now)); } return now; };
  const fire = (events, t) => (events[t] || []).forEach(f => f({}));
  return {
    el, inner, lines, attrs, io, observers, intersect, play, timers, writes, rect, doc,
    text: () => current, label: () => { const sr = siblings.find(x => !x.removed); return sr ? sr.textContent : null; }, hiddenAttr: () => innerAttrs['aria-hidden'] ?? null, srClass: () => (siblings[0] ? siblings[0].className : null), state: () => attrs['data-reveal-state'],
    win: t => fire(winEvents, t), docEvt: t => fire(docEvents, t), runTimers: () => timers.splice(0).forEach(t => t.f()),
  };
}

const out = {};
const finalFor = t => { const r = run({ text: t, top: 5000 }); r.intersect(); const elapsed = r.play(); return { final: r.text(), first: r.writes[1], elapsed, writes: r.writes.length }; };
switch (scenario) {
  case 'final': out.cases = ['1,234,567', '12.5K', '١٬٢٣٤٬٥٦٧', '+٣٫٥ مليون', '1.03B', '948M pts', '+12%'].map(t => ({ text: t, ...finalFor(t) })); break;
  case 'skip': out.cases = ['12:30', '1.5.2', '-5', '−5', '#4', '3-4', '10/12', 'n/a', '0'].map(t => { const r = run({ text: t, top: 5000 }); return { text: t, watched: r.io ? r.io.watched.length : 0, writes: r.writes.length }; }); break;
  case 'table': { const r = run({ text: '1,234', inTable: true, top: 5000 }); out.observers = r.observers.length; out.writes = r.writes.length; break; }
  case 'reduced': {
    const c = run({ text: '1,234', reduced: true }); const d = run({ text: '', kind: 'draw', reduced: true }); const n = run({ text: '1,234', top: 5000 });
    out.observers = c.observers.length; out.writes = c.writes.length; out.drawState = d.state() || null; out.drawObservers = d.observers.length; out.normal = n.observers.length; break;
  }
  case 'once': { const r = run({ text: '1,234,567', top: 5000 }); r.intersect(); r.play(); const n = r.writes.length; r.intersect(); r.intersect(); r.play(); out.before = n; out.after = r.writes.length; out.watched = r.io.watched.length; out.thresholds = r.io.o.threshold; break; }
  case 'aboveFold': { const r = run({ text: '1,234,567', top: 100 }); out.afterInit = r.text(); out.watched = r.io.watched.length; out.frames = 'pending'; r.play(); out.final = r.text(); out.label = r.label(); break; }
  case 'belowFold': {
    const mk = () => run({ text: '1,234,567', top: 5000 });
    const r = mk(); out.armedText = r.text(); out.label = r.label(); out.ariaHidden = r.hiddenAttr(); out.srClass = r.srClass(); out.finalAttr = r.attrs['data-reveal-final']; out.watched = r.io.watched.length;
    const restored = {}; for (const [name, f] of [['beforeprint', x => x.win('beforeprint')], ['pagehide', x => x.win('pagehide')], ['hidden', x => { x.doc.hidden = true; x.docEvt('visibilitychange'); }]]) { const x = mk(); f(x); restored[name] = { text: x.text(), label: x.label(), ariaHidden: x.hiddenAttr() ?? null, finalAttr: x.attrs['data-reveal-final'] ?? null }; }
    out.restored = restored;
    const v = mk(); v.doc.hidden = false; v.docEvt('visibilitychange'); out.visibleKeepsArmed = v.text();
    const z = run({ text: '1,234', top: 5000, height: 0 }); z.runTimers(); out.zeroRectFallback = z.text(); out.zeroRectTimerDelay = 10000;
    const w = mk(); w.runTimers(); out.laidOutStaysArmed = w.text();
    break;
  }
  case 'draw': {
    const r = run({ text: '', kind: 'draw', top: 5000 });
    out.armed = r.state(); out.pathLength = r.lines[0].attrs.pathLength; r.intersect(); out.running = r.state(); r.runTimers();
    out.afterState = r.state() ?? null; out.afterPathLength = r.lines[0].attrs.pathLength ?? null;
    const t = run({ text: '', kind: 'draw', top: 5000, height: 4000 }); t.io.cb([{ isIntersecting: true, intersectionRatio: 0.1, intersectionRect: { height: 500 }, target: t.el }]); out.tallRuns = t.state();
    const s = run({ text: '', kind: 'draw', top: 5000, height: 4000 }); s.io.cb([{ isIntersecting: true, intersectionRatio: 0.05, intersectionRect: { height: 100 }, target: s.el }]); out.tinyWaits = s.state();
    const a = run({ text: '', kind: 'draw', top: 100 }); out.aboveFoldDraw = a.state();
    const p = run({ text: '', kind: 'draw', top: 5000 }); p.win('beforeprint'); out.printState = p.state() ?? null; break;
  }
  case 'container': {
    // A wrapper (data-reveal=count) around two stat values, one of them in a table, one not a plain number.
    const log = []; const mkVal = (text, inTable) => { let cur = text; const at = {}; const o = { after() {}, text: () => cur, writes: [text], getAttribute: k => at[k] ?? null, setAttribute: (k, v) => { at[k] = v; }, removeAttribute: k => { delete at[k]; }, hasAttribute: k => k in at, matches: s => s === '.k-stat__value', closest: s => (s === 'table' && inTable ? {} : null), getBoundingClientRect: () => ({ top: 5000, height: 40, bottom: 5040 }), querySelector: () => null, querySelectorAll: () => [] }; Object.defineProperty(o, 'textContent', { get() { return cur; }, set(v) { cur = v; o.writes.push(v); } }); return o; };
    const a = mkVal('1,234', false), b = mkVal('12:30', false), c = mkVal('99', true), d = mkVal('7.5K', false);
    const wrap = { attrs: { 'data-reveal': 'count' }, getAttribute(k) { return this.attrs[k] ?? null; }, setAttribute(k, v) { this.attrs[k] = v; }, hasAttribute(k) { return k in this.attrs; }, matches: () => false, closest: () => null, querySelectorAll: s => (s === '.k-stat__value' ? [a, b, c, d] : []), querySelector: () => null };
    const observers = []; class IO { constructor(cb) { this.cb = cb; this.watched = []; observers.push(this); } observe(t) { this.watched.push(t); } unobserve(t) { this.watched = this.watched.filter(x => x !== t); } }
    const frames = []; let now = 0;
    const ctx = { document: { readyState: 'complete', hidden: false, documentElement: {}, createElement: () => ({ remove() {} }), querySelectorAll: s => (s === '[data-reveal]' ? [wrap] : []), addEventListener() {} }, window: { innerHeight: 800 }, performance: { now: () => now }, requestAnimationFrame: f => frames.push(f), setTimeout: () => 0, addEventListener() {}, getComputedStyle: () => ({ getPropertyValue: () => '600ms' }), matchMedia: () => ({ matches: false }), IntersectionObserver: IO, Number, Math, RegExp, Array, String, Map, parseFloat, Set, console };
    vm.runInNewContext(src, ctx);
    const io = observers[0];
    out.watched = io.watched.length; out.armed = [a.textContent, b.textContent, c.textContent, d.textContent];
    io.cb(io.watched.slice().map(t => ({ isIntersecting: true, intersectionRatio: 1, intersectionRect: { height: 40 }, target: t })));
    for (let n = 0; frames.length && n < 100; n++) { now += 16; frames.splice(0).forEach(f => f(now)); }
    out.final = [a.textContent, b.textContent, c.textContent, d.textContent]; break;
  }
  case 'drawContainer': {
    const mk = () => ({ attrs: {}, setAttribute(k, v) { this.attrs[k] = v; }, removeAttribute(k) { delete this.attrs[k]; } });
    const l1 = mk(), l2 = mk(); const at = { 'data-reveal': 'draw' };
    const wrap = { getAttribute: k => at[k] ?? null, setAttribute: (k, v) => { at[k] = v; }, removeAttribute: k => { delete at[k]; }, hasAttribute: k => k in at, matches: () => false, closest: () => null, getBoundingClientRect: () => ({ top: 5000, height: 40, bottom: 5040 }), querySelectorAll: s => (s.includes('k-spark') ? [l1, l2] : []), querySelector: () => null };
    const observers = []; class IO { constructor(cb) { this.cb = cb; this.watched = []; observers.push(this); } observe(t) { this.watched.push(t); } unobserve() {} }
    const ctx = { document: { readyState: 'complete', hidden: false, documentElement: {}, querySelectorAll: s => (s === '[data-reveal]' ? [wrap] : []), addEventListener() {} }, window: { innerHeight: 800 }, performance: { now: () => 0 }, requestAnimationFrame() {}, setTimeout: () => 0, addEventListener() {}, getComputedStyle: () => ({ getPropertyValue: () => '600ms' }), matchMedia: () => ({ matches: false }), IntersectionObserver: IO, Number, Math, RegExp, Array, String, Map, parseFloat, Set, console };
    vm.runInNewContext(src, ctx);
    out.armed = at['data-reveal-state']; out.pathLengths = [l1.attrs.pathLength, l2.attrs.pathLength];
    observers[0].cb([{ isIntersecting: true, intersectionRatio: 1, intersectionRect: { height: 40 }, target: wrap }]); out.running = at['data-reveal-state']; break;
  }
  case 'ratio': {
    const r = run({ text: '1,234', top: 5000 });
    const cb = (ratio, h) => r.io.cb([{ isIntersecting: true, intersectionRatio: ratio, intersectionRect: { height: h }, target: r.el }]);
    cb(0.05, 2); out.afterLow = { text: r.text(), watched: r.io.watched.length, frames: r.writes.length };
    cb(0.35, 14); out.afterHigh = { watched: r.io.watched.length }; r.play(); out.final = r.text(); out.writes = r.writes.length; break;
  }
  case 'duration': { out.ms = ['600ms', '0.3s', '2000ms', '300ms'].map(m => { const r = run({ text: '1,234', top: 5000, ms: m }); r.intersect(); return r.play(); }); break; }
  default: throw new Error('unknown scenario ' + scenario);
}
console.log(JSON.stringify(out));
