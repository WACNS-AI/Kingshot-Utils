// Turns the site's ES modules into one script a harness can run in a stub DOM (vm.runInNewContext): each file becomes a function
// that runs once, `import` reads the exports of that run and `export` collects names. Only the forms the site's modules use:
//   import { a, b as c } from "./x.js";   import "./x.js";   export function f() {}   export const x = ...;   export let y = ...;
// The same file imported twice is one instance, as in a browser.
const fs = require('fs'); const path = require('path');

function bundle(jsRoot, entries) {
  const defs = {};
  function load(file) {
    const id = path.relative(jsRoot, file).split(path.sep).join('/');
    if (id in defs) return id;
    defs[id] = null; // marks "being read" so a cycle cannot loop
    let src = fs.readFileSync(file, 'utf8').replace(/^\uFEFF/, '');
    const exported = [];
    src = src.replace(/^import\s+(?:\{([^}]*)\}\s+from\s+)?"([^"]+)";?[ \t]*$/gm, (m, names, spec) => {
      const dep = load(path.resolve(path.dirname(file), spec));
      if (!names) return `__require(${JSON.stringify(dep)});`;
      return `const {${names.split(',').map(n => n.trim()).filter(Boolean).map(n => n.replace(/\s+as\s+/, ': ')).join(', ')}} = __require(${JSON.stringify(dep)});`;
    });
    src = src.replace(/^export\s+(async\s+)?(function|const|let)\s+([A-Za-z_$][\w$]*)/gm, (m, a, kind, name) => { exported.push(name); return `${a || ''}${kind} ${name}`; });
    if (/^\s*(import|export)\s/m.test(src)) throw new Error('module form not handled in ' + id);
    defs[id] = `function (__require, __exports) {\n${src}\n${exported.map(n => `__exports.${n} = ${n};`).join('\n')}\n}`;
    return id;
  }
  const ids = entries.map(e => load(path.join(jsRoot, e)));
  const table = Object.entries(defs).map(([id, fn]) => `${JSON.stringify(id)}: ${fn}`).join(',\n');
  return `(function () {\nconst __defs = {\n${table}\n};\nconst __done = {};\nfunction __require(id) {\n if (!(id in __done)) { __done[id] = {}; __defs[id](__require, __done[id]); }\n return __done[id];\n}\n${ids.map(i => `__require(${JSON.stringify(i)});`).join('\n')}\n})();`;
}

module.exports = { bundle };
