// Runs core.js in a stub DOM with nested closed folds and replays a load with a hash and a hashchange: the folds around the
// hash target (or the target itself) open, a closed fold elsewhere stays closed, an open one stays open, and the target is
// scrolled into view only when something opened.
const vm = require('vm');
const { bundle } = require('./module-bundle');
const src = bundle(process.argv[2], ["core.js"]);

function load(hash) {
  const listeners = {};
  const details = (id, open, parent) => {
    const d = { id, open, parentElement: parent || null, scrolled: 0 };
    d.closest = s => (s === 'details' ? d : null);
    d.scrollIntoView = () => { d.scrolled++; };
    d.parentElement && (d.parentElement.child = d);
    return d;
  };
  const outer = details('runs', false);
  const inner = details('runs-list', false, outer);
  const other = details('sources', false);
  const open = details('players', true);
  // closest('details') of a plain element finds its nearest fold; of a fold, itself; a fold's parentElement is the nearest ancestor.
  outer.parentElement = null;
  inner.parentElement = { closest: s => (s === 'details' ? outer : null) };
  const row = { id: 'row', scrolled: 0, closest: s => (s === 'details' ? inner : null), scrollIntoView() { row.scrolled++; } };
  const byId = { runs: outer, 'runs-list': inner, sources: other, players: open, row };
  const doc = {
    readyState: 'complete', documentElement: { lang: 'en', dir: 'ltr', clientWidth: 1280 }, activeElement: null,
    getElementById: id => byId[id] || null, addEventListener() {}, querySelectorAll: () => [], querySelector: () => null,
  };
  const win = {
    location: { pathname: '/', search: '', hash }, sessionStorage: { getItem: () => null, setItem() {}, removeItem() {} },
    addEventListener(t, f) { (listeners[t] = listeners[t] || []).push(f); }, CSS: { supports: () => false },
  };
  const ctx = { window: win, document: doc, setTimeout: () => 0, setInterval: () => 0, Intl, Date, Math, parseInt, isNaN, String, Object, Array, decodeURIComponent, navigator: { language: 'en' }, console };
  vm.runInNewContext(src, ctx);
  return { outer, inner, other, open, row, win, fire: t => (listeners[t] || []).forEach(f => f({ type: t })) };
}

const results = {}; let ok = true;
function check(name, run, want) { const got = run(); results[name] = got; if (JSON.stringify(got) !== JSON.stringify(want)) ok = false; }

check('aRowInsideNestedClosedFoldsOpensBothAndScrolls', () => { const p = load('#row'); return [p.inner.open, p.row.scrolled]; }, [true, 1]);
check('theOuterFoldOpensToo', () => { const p = load('#row'); return [p.outer.open]; }, [true]);
check('aFoldAsTheTargetOpensItself', () => { const p = load('#sources'); return [p.other.open, p.other.scrolled]; }, [true, 1]);
check('otherClosedFoldsStayClosed', () => { const p = load('#row'); return [p.other.open]; }, [false]);
check('anAlreadyOpenFoldIsNotScrolled', () => { const p = load('#players'); return [p.open.open, p.open.scrolled]; }, [true, 0]);
check('noHashChangesNothing', () => { const p = load(''); return [p.outer.open, p.inner.open, p.other.open]; }, [false, false, false]);
check('anUnknownIdChangesNothing', () => { const p = load('#nope'); return [p.outer.open, p.other.open]; }, [false, false]);
check('hashchangeOpensToo', () => { const p = load(''); p.win.location.hash = '#sources'; p.fire('hashchange'); return [p.other.open]; }, [true]);

console.log(JSON.stringify(results));
process.exit(ok ? 0 : 1);
