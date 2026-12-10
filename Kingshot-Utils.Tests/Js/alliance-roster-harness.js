// Runs the pure selection logic of js/features/alliance-roster.js in a bare context and prints the states for a few selections.
const vm = require('vm');
const fs = require('fs'); const path = require('path');
const src = fs.readFileSync(path.join(process.argv[2], 'features', 'alliance-roster.js'), 'utf8');
const mod = { exports: {} };
vm.runInNewContext(src, { module: mod, encodeURIComponent, parseInt, String, globalThis: {} });
const api = mod.exports;
const base = '/players/compare?ids=';
console.log(JSON.stringify({
  none: api.selectionState([], 6, base),
  one: api.selectionState(['1001'], 6, base),
  three: api.selectionState(['1001', '1002', '1003'], 6, base),
  seven: api.selectionState(['1', '2', '3', '4', '5', '6', '7'], 6, base),
}));
