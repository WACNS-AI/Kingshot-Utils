// The "live updates are paused" strip sits above #main, outside it. A swap that only replaces #main left it stale. Runs shared/swap.js's
// swapMain in a stub DOM and checks the strip is replaced, added before #main, or removed to match the fetched page, and that the
// swapped-in strip is announced (ks:swapped) so its <time data-local> gets the viewer's local time.
const fs = require('fs'); const os = require('os'); const path = require('path'); const vm = require('vm');
const { bundle } = require('./module-bundle');
const root = path.resolve(process.argv[2]);

function strip(label) {
  const node = { label, removed: false, replaced: null, replaceWith(n) { this.replaced = n; page.strip = n; }, remove() { this.removed = true; page.strip = null; } };
  return node;
}
const page = { strip: null };

function run(oldStrip, newStrip) {
  const old = oldStrip ? strip('old') : null;
  page.strip = old;
  const announced = [];
  const main = { innerHTML: '<old>', removeAttribute() {}, parentNode: { insertBefore: (n, ref) => { if (ref === main) page.strip = n; } } };
  const incoming = newStrip ? { label: 'new' } : null;
  const doc = {
    title: 'Old', getElementById: id => (id === 'main' ? main : null), querySelector: s => (s === '.k-source-status' ? page.strip : null),
    importNode: n => ({ ...n, imported: true, replaceWith() {}, remove() {} }),
    querySelectorAll: () => ({ forEach() {} }), createElement: () => ({}), head: { appendChild() {} },
    dispatchEvent: ev => { announced.push(ev.detail === main ? 'main' : ev.detail && ev.detail.label); return true; },
  };
  const win = { location: { href: 'https://x.test/kvk', pathname: '/kvk', assign() {} }, scrollX: 0, scrollY: 0, scrollTo() {}, fetch() {}, DOMParser: null };
  win.DOMParser = function () { this.parseFromString = () => ({ title: 'New', getElementById: id => (id === 'main' ? { innerHTML: '<fresh>' } : null),
    querySelector: s => (s === '.k-source-status' ? incoming : null), querySelectorAll: () => [] }); };
  const entry = path.join(os.tmpdir(), 'swap-strip-entry-' + process.pid + '.js');
  fs.writeFileSync(entry, `import { swapMain } from ${JSON.stringify(path.join(root, 'shared', 'swap.js').split(path.sep).join('/'))};\nwindow.__swapMain = swapMain;\n`);
  const ctx = { window: win, document: doc, DOMParser: win.DOMParser, URL, CustomEvent: function (type, init) { this.type = type; this.detail = init && init.detail; }, Array, console };
  try { vm.runInNewContext(bundle(root, [path.relative(root, entry)]), ctx); } finally { fs.unlinkSync(entry); }
  const result = win.__swapMain('<html>', '/kvk', true);
  return { result, strip: page.strip, old, announced, main };
}

const fails = [];
const both = run(true, true);
if (both.result !== true || !both.strip || both.strip.label !== 'new' || both.old.replaced !== both.strip) fails.push('both: strip not replaced with the new one');
if (!both.announced.includes('new')) fails.push('both: swapped-in strip not announced');

const added = run(false, true);
if (!added.strip || added.strip.label !== 'new') fails.push('added: strip not inserted before #main');
if (!added.announced.includes('new')) fails.push('added: strip not announced');

const removed = run(true, false);
if (removed.strip !== null || !removed.old.removed) fails.push('removed: stale strip still on the page');

const none = run(false, false);
if (none.strip !== null || none.result !== true) fails.push('none: unexpected strip');
if (both.announced[0] !== 'main') fails.push('main is announced first');

console.log(JSON.stringify({ fails }));
process.exit(fails.length ? 1 : 0);
