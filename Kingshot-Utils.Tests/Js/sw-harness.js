// Runs the generated service worker (argv[2] = a rendered sw.js) in a stub worker scope and replays requests through its fetch
// handler. Checks what it may keep and what must stay network only. Exits non-zero with a message on the first failure.
const vm = require('vm');
const fs = require('fs');
const src = fs.readFileSync(process.argv[2], 'utf8');
const ORIGIN = 'https://site.test';

function makeScope(fetchImpl) {
  const stores = new Map();
  const listeners = {};
  const cacheOf = name => {
    if (!stores.has(name)) stores.set(name, new Map());
    const m = stores.get(name);
    return {
      match: r => Promise.resolve(m.get(typeof r === 'string' ? new URL(r, ORIGIN).href : r.url)),
      put: (r, res) => { m.set(r.url, res); return Promise.resolve(); },
      add: r => { const req = typeof r === 'string' ? { url: new URL(r, ORIGIN).href } : r; m.set(req.url, { ok: true, type: 'basic', url: req.url, clone() { return this; } }); return Promise.resolve(); },
      keys: () => Promise.resolve([...m.keys()].map(url => ({ url }))),
      delete: r => Promise.resolve(m.delete(r.url)),
    };
  };
  class Request { constructor(u, o) { this.url = new URL(u, ORIGIN).href; this.method = 'GET'; Object.assign(this, o || {}); } }
  class URLX extends URL {}
  const self = {
    location: { origin: ORIGIN },
    addEventListener(t, f) { (listeners[t] = listeners[t] || []).push(f); },
    skipWaiting: () => Promise.resolve(),
    clients: { claim: () => Promise.resolve() },
    importScripts() {},
  };
  const ctx = {
    self, URL, Request, Response: { error: () => ({ error: true }) }, Promise, setTimeout, console, importScripts() {},
    caches: {
      open: n => Promise.resolve(cacheOf(n)),
      keys: () => Promise.resolve([...stores.keys()]),
      delete: n => Promise.resolve(stores.delete(n)),
    },
    fetch: fetchImpl,
  };
  vm.runInNewContext(src, ctx);
  const dispatch = (type, ev) => { (listeners[type] || []).forEach(f => f(ev)); };
  return { stores, dispatch, ctx };
}

async function lifecycle(scope, type) {
  let p = null;
  scope.dispatch(type, { waitUntil: x => { p = x; } });
  await p;
}

// Replays a fetch; returns { handled, response }.
async function replay(scope, req) {
  let answer; let handled = false;
  const waits = [];
  scope.dispatch('fetch', { request: Object.assign({ method: 'GET', mode: 'no-cors' }, req), respondWith: p => { handled = true; answer = p; }, waitUntil: p => { waits.push(p); } });
  return { handled, waits, response: handled ? await answer : null };
}

const fail = m => { console.error('FAIL: ' + m); process.exit(1); };
const ok = (c, m) => { if (!c) fail(m); };
const okRes = (url, extra) => Object.assign({ ok: true, type: 'basic', url, clone() { return this; } }, extra || {});

const mode = process.argv[3] || 'all';

async function installMode() {
  // The offline page must be saved or the install fails; a missing brand image does not fail it.
  const failing = u => Promise.reject(new Error('down'));
  const bad = makeScope(function (u) { return failing(u); });
  // cache.add in the stub never rejects, so make it reject for chosen urls.
  const mk = reject => {
    const sc = makeScope(() => Promise.resolve(okRes('x')));
    const open = sc.ctx.caches.open;
    sc.ctx.caches.open = n => open(n).then(c => Object.assign({}, c, { add: r => (reject(r.url) ? Promise.reject(new Error('add')) : c.add(r)) }));
    return sc;
  };
  let failed = false;
  const a = mk(u => u.endsWith('/offline'));
  let p = null; a.dispatch('install', { waitUntil: x => { p = x; } });
  await p.catch(() => { failed = true; });
  ok(failed, 'install fails when /offline cannot be cached');
  const b = mk(u => u.includes('/img/'));
  p = null; b.dispatch('install', { waitUntil: x => { p = x; } });
  await p; // must resolve
}

async function neverMode() {
  const scope = makeScope(() => Promise.reject(new Error('offline')));
  await lifecycle(scope, 'install');
  for (const path of ['/signin/callback', '/account/x', '/admin', '/notifications', '/me/calendar.ics'])
    ok(!(await replay(scope, { url: ORIGIN + path, mode: 'navigate' })).handled, path + ' navigation is never answered by the worker');
  ok((await replay(scope, { url: ORIGIN + '/players', mode: 'navigate' })).handled, 'an ordinary page still gets the offline fallback');
}

async function takeoverMode() {
  let skipped = 0; let claimed = 0;
  const run = active => {
    const sc = makeScope(() => Promise.resolve(okRes('x')));
    sc.ctx.self.registration = { active };
    sc.ctx.self.skipWaiting = () => { skipped++; return Promise.resolve(); };
    sc.ctx.self.clients.claim = () => { claimed++; return Promise.resolve(); };
    return sc;
  };
  const first = run(null);
  await lifecycle(first, 'install'); await lifecycle(first, 'activate');
  ok(skipped === 1, 'the very first worker activates at once');
  const update = run({ state: 'activated' });
  await lifecycle(update, 'install'); await lifecycle(update, 'activate');
  ok(skipped === 1, 'an update waits for the next visit instead of taking over open pages');
  ok(claimed === 0, 'the worker never claims pages that are already open');
}

async function waitUntilMode() {
  const scope = makeScope(u => Promise.resolve(okRes(u.url)));
  await lifecycle(scope, 'install');
  const r = await replay(scope, { url: ORIGIN + '/js/a.js?v=1' });
  ok(r.handled && r.waits.length === 1, 'the cache write is tied to the fetch event with waitUntil');
  await Promise.all(r.waits);
}

if (mode === 'install') installMode().then(() => console.log('ok')).catch(e => fail(e && e.stack || String(e)));
else if (mode === 'never') neverMode().then(() => console.log('ok')).catch(e => fail(e && e.stack || String(e)));
else if (mode === 'takeover') takeoverMode().then(() => console.log('ok')).catch(e => fail(e && e.stack || String(e)));
else if (mode === 'waituntil') waitUntilMode().then(() => console.log('ok')).catch(e => fail(e && e.stack || String(e)));
else (async () => {
  const hits = [];
  let online = true;
  const scope = makeScope(u => { hits.push(u.url || u); return online ? Promise.resolve(okRes(u.url || u, { fromNetwork: true })) : Promise.reject(new Error('offline')); });
  await lifecycle(scope, 'install');
  const names = [...scope.stores.keys()];
  ok(names.length === 1 && names[0].startsWith('static-'), 'one static cache is made on install: ' + names);
  const kept = [...scope.stores.get(names[0]).keys()];
  ok(kept.includes(ORIGIN + '/offline'), 'the offline page is precached');

  // Posts, other sites and personal or admin paths are not handled (the browser goes to the network).
  ok(!(await replay(scope, { url: ORIGIN + '/css/app.css?v=1', method: 'POST' })).handled, 'a POST is network only');
  ok(!(await replay(scope, { url: 'https://cdn.other.test/a.png?v=1' })).handled, 'another site is network only');
  for (const p of ['/admin/x.js?v=1', '/account/me.png?v=1', '/notifications/a.css?v=1', '/me/calendar.ics?v=1', '/api/x?v=1', '/sw.js?v=1'])
    ok(!(await replay(scope, { url: ORIGIN + p })).handled, p + ' is never cached');
  ok(!(await replay(scope, { url: ORIGIN + '/players/123' })).handled, 'a non-file request without a version is network only');
  ok(!(await replay(scope, { url: ORIGIN + '/img/abc123' })).handled, 'a content-addressed image without ?v= is network only');

  // A static file with a version: fetched once, then answered from the cache.
  ok(!(await replay(scope, { url: ORIGIN + '/css/app.css?v=abc' })).handled, 'stylesheets are left to the browser cache (view transitions need them on time)');
  const css = ORIGIN + '/js/app.js?v=abc';
  const first = await replay(scope, { url: css });
  ok(first.handled && first.response.fromNetwork, 'a versioned file is fetched the first time');
  const before = hits.length;
  const second = await replay(scope, { url: css });
  ok(second.handled && hits.length === before, 'a versioned file is answered from the cache the second time');

  // Pages: network first, never stored; the offline page only when the fetch fails.
  const nav = { url: ORIGIN + '/players/5?x=1', mode: 'navigate' };
  const live = await replay(scope, nav);
  ok(live.handled && live.response.fromNetwork, 'a page comes from the network');
  const stored = [...scope.stores.get(names[0]).keys()];
  ok(!stored.some(k => k.includes('/players/')), 'a page is never stored');
  online = false;
  const off = await replay(scope, nav);
  ok(off.handled && off.response.url === ORIGIN + '/offline', 'the offline page is shown when the network fails');
  online = true;

  // The cache keeps at most maxStaticEntries, and the precached files are never dropped.
  const max = JSON.parse(/const CONFIG = (\{.*\});/.exec(src)[1]).maxStaticEntries;
  for (let i = 0; i < max + 10; i++) await replay(scope, { url: ORIGIN + '/js/f' + i + '.js?v=1' });
  const total = scope.stores.get(names[0]).size;
  ok(total <= max, 'the cache stays within maxStaticEntries: ' + total + ' > ' + max);
  ok(scope.stores.get(names[0]).has(ORIGIN + '/offline'), 'trimming keeps the offline page');

  // A new worker version deletes the old cache on activate.
  scope.stores.set('static-old', new Map());
  scope.stores.set('other-app', new Map());
  await lifecycle(scope, 'activate');
  ok(!scope.stores.has('static-old'), 'an old static cache is deleted');
  ok(scope.stores.has('other-app'), 'a cache this worker does not own is left alone');
  console.log('ok');
})().catch(e => fail(e && e.stack || String(e)));
