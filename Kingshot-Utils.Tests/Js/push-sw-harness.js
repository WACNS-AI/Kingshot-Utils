// Runs the push handlers of the service worker (wwwroot/js/k/sw-push.js, argv[2]) in a stub worker scope.
const vm = require('vm');
const fs = require('fs');
const src = fs.readFileSync(process.argv[2], 'utf8');
const ORIGIN = 'https://site.test';

const fail = m => { console.error('FAIL: ' + m); process.exit(1); };
const ok = (c, m) => { if (!c) fail(m); };

function scope(opts) {
  opts = opts || {};
  const listeners = {};
  const shown = [];
  const opened = [];
  const fetched = [];
  const focused = [];
  const self = {
    location: { origin: ORIGIN },
    navigator: { language: opts.language || 'en-US' },
    addEventListener(t, f) { (listeners[t] = listeners[t] || []).push(f); },
    registration: {
      showNotification: (title, o) => { shown.push({ title, options: o }); return Promise.resolve(); },
      pushManager: { subscribe: o => Promise.resolve({ endpoint: 'https://fcm.googleapis.com/new', options: o, toJSON() { return { endpoint: this.endpoint, keys: { p256dh: 'k', auth: 'a' } }; } }) },
    },
    clients: {
      matchAll: () => Promise.resolve(opts.windows || []),
      openWindow: u => { opened.push(u); return Promise.resolve(); },
    },
  };
  const ctx = { self, URL, Promise, JSON, String, console, fetch: (u, o) => { fetched.push({ url: u, options: o }); return Promise.resolve({ ok: true }); } };
  vm.runInNewContext(src, ctx);
  const run = async (type, ev) => {
    const waits = [];
    ev.waitUntil = p => waits.push(p);
    (listeners[type] || []).forEach(f => f(ev));
    await Promise.all(waits);
  };
  return { run, shown, opened, fetched, focused, listeners };
}

(async () => {
  const mode = process.argv[3];
  if (mode === 'push') {
    const s = scope();
    await s.run('push', { data: { json: () => ({ title: 'New code', body: 'ABC123', url: '/gift-codes', tag: 'gift:ABC', lang: 'ar', dir: 'rtl', ts: 5 }) } });
    ok(s.shown.length === 1, 'one notification shown');
    const n = s.shown[0];
    ok(n.title === 'New code' && n.options.body === 'ABC123', 'title and body');
    ok(n.options.tag === 'gift:ABC' && n.options.renotify === true, 'the tag replaces the older banner');
    ok(n.options.dir === 'rtl' && n.options.lang === 'ar', 'language and direction');
    ok(n.options.data.url === '/gift-codes', 'the address is kept');
    ok(n.options.icon && n.options.badge, 'icon and badge');
  } else if (mode === 'empty') {
    const en = scope();
    await en.run('push', { data: null });
    ok(en.shown.length === 1 && en.shown[0].options.body === 'You have a new alert', 'a push with no payload shows the generic text');
    const ar = scope({ language: 'ar-SA' });
    await ar.run('push', { data: { json: () => { throw new Error('bad'); } } });
    ok(ar.shown[0].options.body !== 'You have a new alert', 'the generic text follows the browser language');
  } else if (mode === 'unsafe') {
    const s = scope();
    await s.run('push', { data: { json: () => ({ title: 't', body: 'b', url: 'https://evil.example/x' }) } });
    ok(s.shown[0].options.data.url === '/', 'an address that is not site relative opens the home page');
    const t = scope();
    await t.run('push', { data: { json: () => ({ title: 't', body: 'b', url: '//evil.example' }) } });
    ok(t.shown[0].options.data.url === '/', 'a protocol relative address opens the home page');
  } else if (mode === 'click') {
    const closed = [];
    const s = scope();
    await s.run('notificationclick', { notification: { data: { url: '/events' }, close: () => closed.push(1) } });
    ok(closed.length === 1, 'the banner closes');
    ok(s.opened.length === 1 && s.opened[0] === ORIGIN + '/events', 'opens the page: ' + s.opened[0]);
    const focused = [];
    const w = scope({ windows: [{ url: ORIGIN + '/events', focus: () => { focused.push(1); return Promise.resolve(); } }] });
    await w.run('notificationclick', { notification: { data: { url: '/events' }, close() {} } });
    ok(focused.length === 1 && w.opened.length === 0, 'a window already on the page is focused, not duplicated');
    const x = scope();
    await x.run('notificationclick', { notification: { data: { url: 'https://evil.example/' }, close() {} } });
    ok(x.opened[0] === ORIGIN + '/', 'a foreign address opens the home page');
  } else if (mode === 'change') {
    const s = scope();
    const old = { endpoint: 'https://fcm.googleapis.com/old', options: { applicationServerKey: new Uint8Array(1), userVisibleOnly: true } };
    await s.run('pushsubscriptionchange', { oldSubscription: old, newSubscription: null });
    ok(s.fetched.length === 1, 'posts once');
    const f = s.fetched[0];
    ok(f.url === '/notifications/push/renew', 'to the renew endpoint (not subscribe)');
    ok(f.options.credentials === 'omit', 'cookies are not sent');
    const body = JSON.parse(f.options.body);
    ok(body.oldEndpoint === old.endpoint && body.subscription.endpoint === 'https://fcm.googleapis.com/new', 'old endpoint and new subscription');
    ok(!('RequestVerificationToken' in (f.options.headers || {})), 'no antiforgery token in the worker');
  } else {
    fail('unknown mode ' + mode);
  }
  console.log('ok');
})().catch(e => fail(String(e && e.stack || e)));
