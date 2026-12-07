// Runs the site modules in a stub DOM holding two popover menus (a top navigation tab and the account button) and replays their
// toggle and focus events. The browser itself opens and closes popovers (Escape, a click outside); core.js keeps the
// button's aria-expanded in step, places a menu under its button where CSS anchor positioning is missing, and closes it
// when Tab moves the focus out of it.
const fs = require('fs'); const vm = require('vm');
const { bundle } = require('./module-bundle');
// argv[2] is the site's wwwroot/js folder; the modules a page with this feature loads, as the layout would.
const src = bundle(process.argv[2], ["k/core.js"]);

function load(opts) {
  const o = Object.assign({ anchored: false, dir: 'ltr', width: 1280 }, opts || {});
  const doc = {
    readyState: 'complete', documentElement: { lang: 'en', dir: o.dir, clientWidth: o.width }, activeElement: null,
    getElementById: () => null, addEventListener() {},
  };
  const pop = (id, cls, button, popWidth) => {
    const props = {}; const attrs = {}; const listeners = {}; const own = new Set();
    const p = {
      id, open: false, hidden: 0,
      classList: { contains: c => cls.includes(c) },
      style: { setProperty(k, v) { props[k] = v; }, removeProperty(k) { delete props[k]; } },
      setAttribute(k, v) { attrs[k] = v; }, removeAttribute(k) { delete attrs[k]; },
      getBoundingClientRect: () => ({ width: popWidth }),
      matches: s => (s === ':popover-open' ? p.open : false),
      hidePopover() { p.open = false; p.hidden++; },
      contains: n => n === p || own.has(n),
      addEventListener(t, f) { (listeners[t] = listeners[t] || []).push(f); },
      fire(t, ev) { (listeners[t] || []).forEach(f => f(Object.assign({ type: t }, ev || {}))); },
      props, attrs, own, button,
    };
    p.item = { name: id + '-item' }; own.add(p.item);
    return p;
  };
  const button = (name, rect) => { const b = { name, attrs: {}, getBoundingClientRect: () => rect }; b.setAttribute = (k, v) => { b.attrs[k] = v; }; return b; };
  const tabButton = button('tab', { left: 300, right: 380, bottom: 56 });
  const acctButton = button('acct', { left: 1200, right: 1244, bottom: 52 });
  const tab = pop('nav-pop-scout', ['k-pop', 'topnav-pop'], tabButton, 192);
  const acct = pop('acct-pop', ['k-pop', 'k-pop--acct'], acctButton, 192);
  if (o.startOpen) tab.open = true; // a menu that is already open when the script runs
  doc.querySelectorAll = s => (s === '.k-pop[popover]' ? [tab, acct] : []);
  doc.querySelector = s => (s === "[popovertarget='nav-pop-scout']" ? tabButton : s === "[popovertarget='acct-pop']" ? acctButton : null);
  const win = {
    location: { pathname: '/', search: '' }, sessionStorage: { getItem: () => null, setItem() {}, removeItem() {} }, addEventListener() {},
    CSS: { supports: q => o.anchored && q === 'position-area: block-end' },
  };
  const ctx = { window: win, document: doc, setTimeout: () => 0, setInterval: () => 0, Intl, Date, Math, parseInt, isNaN, String, Object, Array, navigator: { language: 'en' }, console };
  vm.runInNewContext(src, ctx);
  return { tab, acct, tabButton, acctButton };
}

const results = {};
let ok = true;
function check(name, run, want) {
  const got = run();
  results[name] = got;
  if (JSON.stringify(got) !== JSON.stringify(want)) ok = false;
}

const open = p => { p.open = true; p.fire('toggle', { newState: 'open' }); };

check('tabMenuOpensUnderItsButtonAtItsStartEdge', () => { const p = load(); open(p.tab); return [p.tab.props['--k-pop-top'], p.tab.props['--k-pop-start'], p.tab.props['--k-pop-end'], 'data-placed' in p.tab.attrs]; }, ['60px', '300px', undefined, true]);
check('rightToLeftMeasuresFromTheRightEdge', () => { const p = load({ dir: 'rtl' }); open(p.tab); return [p.tab.props['--k-pop-start']]; }, ['900px']);
check('menuNearTheEndStaysOnScreen', () => { const p = load({ width: 400 }); open(p.tab); return [p.tab.props['--k-pop-start']]; }, ['200px']);
check('accountMenuHangsFromTheButtonsEndEdge', () => { const p = load(); open(p.acct); return [p.acct.props['--k-pop-end'], p.acct.props['--k-pop-start']]; }, ['36px', undefined]);
check('theShellPlacesMenusWhateverTheBrowserAnchors', () => { const p = load({ anchored: true }); open(p.tab); return [Object.keys(p.tab.props).length, 'data-placed' in p.tab.attrs]; }, [2, true]);
check('closingDoesNotPlace', () => { const p = load(); p.tab.fire('toggle', { newState: 'closed' }); return [Object.keys(p.tab.props).length]; }, [0]);
check('closingClearsThePlacedMark', () => { const p = load(); open(p.tab); p.tab.open = false; p.tab.fire('toggle', { newState: 'closed' }); return ['data-placed' in p.tab.attrs]; }, [false]);
check('buttonSaysWhetherItsMenuIsOpen', () => { const p = load({ anchored: true }); open(p.tab); const opened = p.tabButton.attrs['aria-expanded']; p.tab.open = false; p.tab.fire('toggle', { newState: 'closed' }); return [opened, p.tabButton.attrs['aria-expanded']]; }, ['true', 'false']);
check('buttonsStartFromTheRealState', () => { const p = load({ startOpen: true }); return [p.tabButton.attrs['aria-expanded'], p.acctButton.attrs['aria-expanded']]; }, ['true', 'false']);
check('tabLeavingClosesTheMenu', () => { const p = load(); p.tab.open = true; p.tab.fire('focusout', { relatedTarget: { name: 'page-link' } }); return [p.tab.open]; }, [false]);
check('focusMovingInsideKeepsTheMenu', () => { const p = load(); p.tab.open = true; p.tab.fire('focusout', { relatedTarget: p.tab.item }); return [p.tab.open]; }, [true]);
check('shiftTabBackToItsButtonKeepsTheMenu', () => { const p = load(); p.tab.open = true; p.tab.fire('focusout', { relatedTarget: p.tabButton }); return [p.tab.open]; }, [true]);
check('focusLeavingTheWindowKeepsTheMenu', () => { const p = load(); p.tab.open = true; p.tab.fire('focusout', { relatedTarget: null }); return [p.tab.open]; }, [true]);
check('aClosedMenuIsNotClosedAgain', () => { const p = load(); p.tab.fire('focusout', { relatedTarget: { name: 'x' } }); return [p.tab.hidden]; }, [0]);

console.log(JSON.stringify(results));
process.exit(ok ? 0 : 1);
