// Runs js/features/signups.js in a stub window with the process's own time zone (set TZ before starting Node) and prints the cells
// and blocks it draws for one event start. No DOM is needed: the pure helpers are exported through module.exports.
const vm = require('vm');
const fs = require('fs'); const path = require('path');
const src = fs.readFileSync(path.join(process.argv[2], 'features', 'signups.js'), 'utf8');
const mod = { exports: {} };
vm.runInNewContext(src, { module: mod, Date, Intl, Math, parseInt, String, Array, console, globalThis: {} });
const api = mod.exports;
const cells = api.cellsFor(process.argv[3]);
const blocks = api.blocksOf(cells, parseInt(process.argv[4], 10));
console.log(JSON.stringify({
  first: { iso: cells[0].iso, utcHour: cells[0].utcHour, local: cells[0].local },
  last: { iso: cells[23].iso, utcHour: cells[23].utcHour, local: cells[23].local },
  distinct: new Set(cells.map(c => c.utcHour)).size,
  labels: blocks.map(b => b.label),
}));
