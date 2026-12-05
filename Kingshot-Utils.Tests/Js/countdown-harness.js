// Runs the site modules in a stub DOM with no countdowns at load, then adds one (as an in-place refresh does) and fires the
// 1-second tick: the new element must get its HH:MM:SS text. Exit code 0 on pass.
const fs = require('fs'); const vm = require('vm');
const { bundle } = require('./module-bundle');
// argv[2] is the site's wwwroot/js folder; the modules a page with this feature loads, as the layout would.
const src = bundle(process.argv[2], ["k/core.js", "features/countdown.js"]);
const none = { forEach() {} };
const swapped = { textContent: '--:--:--', getAttribute: () => new Date(Date.now() + 3723000).toISOString(), setAttribute() {}, closest: () => null };
let live = [];
let tick = null; let intervals = 0;
const doc = {
  readyState: 'complete', documentElement: { lang: 'en' }, body: { appendChild() {}, removeChild() {} },
  querySelector: () => null, getElementById: () => null, addEventListener() {},
  querySelectorAll: s => (s === 'time[data-countdown][datetime]' ? live : none),
};
const nav = { language: 'en' };
const win = { location: { pathname: '/', search: '' }, sessionStorage: { getItem: () => null, setItem() {}, removeItem() {} }, navigator: nav, addEventListener() {} };
const ctx = { window: win, document: doc, navigator: nav, setTimeout: () => 0, setInterval: f => { tick = f; intervals++; return 0; }, clearTimeout() {},
  Intl, Date, Math, parseInt, isNaN, String, Promise, console };
vm.runInNewContext(src, ctx);
live = [swapped];
if (tick) tick();
const ok = intervals === 1 && /^01:0[12]:\d\d$/.test(swapped.textContent);
console.log(JSON.stringify({ intervals, text: swapped.textContent }));
process.exit(ok ? 0 : 1);
