// Runs site.js in a stub DOM holding two details.dropdown menus (a top navigation tab and the account button) and
// replays clicks, Escape and focus moves against them: an outside click, Escape and Tab leaving close an open menu;
// a click or focus inside it does not; Escape from inside the menu puts focus back on its button.
const fs = require('fs'); const vm = require('vm');
const src = fs.readFileSync(process.argv[2], 'utf8').replace(/^﻿/, '');

function load() {
  const listeners = {};
  const state = { focused: null };
  const doc = {
    readyState: 'complete', documentElement: { lang: 'en' }, activeElement: null,
    querySelector: () => null, getElementById: () => null,
    addEventListener(t, f) { (listeners[t] = listeners[t] || []).push(f); },
  };
  const menu = (name) => {
    const own = new Set();
    const summary = { name: name + '-summary', focus() { state.focused = this.name; doc.activeElement = this; } };
    const item = { name: name + '-item' };
    own.add(summary); own.add(item);
    const m = { name, open: false, contains: n => own.has(n) || n === m, querySelector: s => (s === 'summary' ? summary : null), listeners: {}, addEventListener(t, f) { (m.listeners[t] = m.listeners[t] || []).push(f); } };
    return { m, summary, item };
  };
  const a = menu('tab'), b = menu('account');
  doc.querySelectorAll = s => (s === 'details.dropdown' ? [a.m, b.m] : []);
  const win = { location: { pathname: '/', search: '' }, sessionStorage: { getItem: () => null, setItem() {}, removeItem() {} }, addEventListener() {} };
  const ctx = { window: win, document: doc, setTimeout: () => 0, setInterval: () => 0, Intl, Date, Math, parseInt, isNaN, String, Object, Array, navigator: { language: 'en' }, console };
  vm.runInNewContext(src, ctx);
  const fire = (type, ev) => (listeners[type] || []).forEach(f => f(Object.assign({ type }, ev || {})));
  const focusout = (m, relatedTarget) => (m.listeners.focusout || []).forEach(f => f({ type: 'focusout', relatedTarget }));
  return { a, b, doc, state, fire, focusout };
}

const results = {};
let ok = true;
function check(name, run, want) {
  const p = load();
  const got = run(p);
  results[name] = got;
  if (JSON.stringify(got) !== JSON.stringify(want)) ok = false;
}

check('outsideClickClosesBoth', p => { p.a.m.open = true; p.b.m.open = true; p.fire('click', { target: { name: 'page' } }); return [p.a.m.open, p.b.m.open]; }, [false, false]);
check('clickInsideKeepsThatMenuOnly', p => { p.a.m.open = true; p.b.m.open = true; p.fire('click', { target: p.a.item }); return [p.a.m.open, p.b.m.open]; }, [true, false]);
check('escapeClosesAndRefocusesWhenFocusWasInside', p => { p.a.m.open = true; p.doc.activeElement = p.a.item; p.fire('keydown', { key: 'Escape' }); return [p.a.m.open, p.state.focused]; }, [false, 'tab-summary']);
check('escapeClosesWithoutStealingFocus', p => { p.a.m.open = true; p.doc.activeElement = { name: 'elsewhere' }; p.fire('keydown', { key: 'Escape' }); return [p.a.m.open, p.state.focused]; }, [false, null]);
check('otherKeysDoNothing', p => { p.a.m.open = true; p.fire('keydown', { key: 'Tab' }); return [p.a.m.open]; }, [true]);
check('tabLeavingClosesTheMenu', p => { p.a.m.open = true; p.focusout(p.a.m, { name: 'page-link' }); return [p.a.m.open]; }, [false]);
check('focusMovingInsideKeepsTheMenu', p => { p.a.m.open = true; p.focusout(p.a.m, p.a.item); return [p.a.m.open]; }, [true]);
check('focusLeavingTheWindowKeepsTheMenu', p => { p.a.m.open = true; p.focusout(p.a.m, null); return [p.a.m.open]; }, [true]);

console.log(JSON.stringify(results));
process.exit(ok ? 0 : 1);
