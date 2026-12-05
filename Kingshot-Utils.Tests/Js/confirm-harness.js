// Runs k/core.js in a stub DOM holding danger confirms (details.k-confirm) and replays Escape presses. One Escape backs out of one
// thing: an open menu is left to the browser; else the confirm holding the focus, else the last one open. Focus returns to the
// confirm's own summary only when it was inside the confirm. An Escape another script already used is left alone.
const vm = require('vm');
const { bundle } = require('./module-bundle');
const src = bundle(process.argv[2], ["k/core.js"]);

function load(opts) {
  const o = Object.assign({ confirms: 2, popoverOpen: false }, opts || {});
  const listeners = {};
  const doc = {
    readyState: 'complete', documentElement: { lang: 'en', dir: 'ltr', clientWidth: 1280 }, activeElement: null,
    getElementById: () => null,
    addEventListener(t, f) { (listeners[t] = listeners[t] || []).push(f); },
  };
  const confirms = [];
  for (let i = 0; i < o.confirms; i++) {
    const inside = new Set();
    const summary = { name: 'summary' + i, focus() { doc.activeElement = summary; } };
    const button = { name: 'yes' + i };
    inside.add(summary); inside.add(button);
    confirms.push({ open: true, summary, button, contains: n => inside.has(n), querySelector: s => (s === 'summary' ? summary : null) });
  }
  const pop = { matches: s => (s === ':popover-open' ? o.popoverOpen : false), addEventListener() {}, setAttribute() {}, contains: () => false, classList: { contains: () => false }, id: 'p' };
  doc.querySelectorAll = s => (s === '.k-pop[popover]' ? [pop] : s === 'details.k-confirm[open]' ? confirms.filter(c => c.open) : []);
  doc.querySelector = () => null;
  const win = { location: { pathname: '/', search: '' }, sessionStorage: { getItem: () => null, setItem() {}, removeItem() {} }, addEventListener() {}, CSS: { supports: () => false } };
  const ctx = { window: win, document: doc, setTimeout: () => 0, setInterval: () => 0, Intl, Date, Math, parseInt, isNaN, String, Object, Array, navigator: { language: 'en' }, console };
  vm.runInNewContext(src, ctx);
  const press = (key, defaultPrevented) => (listeners.keydown || []).forEach(f => f({ key, defaultPrevented: !!defaultPrevented }));
  return { doc, confirms, press };
}

const results = {};
let ok = true;
function check(name, run, want) {
  const got = run();
  results[name] = got;
  if (JSON.stringify(got) !== JSON.stringify(want)) ok = false;
}

check('escapeClosesTheConfirmHoldingTheFocusAndReturnsFocusToItsSummary', () => {
  const t = load({ confirms: 1 }); t.doc.activeElement = t.confirms[0].button; t.press('Escape');
  return [t.confirms[0].open, t.doc.activeElement === t.confirms[0].summary];
}, [false, true]);
check('theConfirmHoldingTheFocusClosesBeforeTheLastOpenOne', () => {
  const t = load(); t.doc.activeElement = t.confirms[0].button; t.press('Escape');
  return [t.confirms[0].open, t.confirms[1].open];
}, [false, true]);
check('withNoFocusInsideTheLastOpenConfirmClosesAndTheFocusStays', () => {
  const t = load(); const outside = { name: 'page' }; t.doc.activeElement = outside; t.press('Escape');
  return [t.confirms[0].open, t.confirms[1].open, t.doc.activeElement === outside];
}, [true, false, true]);
check('onePressClosesOnlyOne', () => { const t = load(); t.press('Escape'); return [t.confirms.filter(c => c.open).length]; }, [1]);
check('anOpenMenuIsLeftToTheBrowser', () => { const t = load({ confirms: 1, popoverOpen: true }); t.press('Escape'); return [t.confirms[0].open]; }, [true]);
check('anEscapeAnotherScriptUsedIsLeftAlone', () => { const t = load({ confirms: 1 }); t.press('Escape', true); return [t.confirms[0].open]; }, [true]);
check('otherKeysDoNothing', () => { const t = load({ confirms: 1 }); t.press('Enter'); return [t.confirms[0].open]; }, [true]);

console.log(JSON.stringify(results));
process.exit(ok ? 0 : 1);
