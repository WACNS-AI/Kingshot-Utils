// Runs the page scripts of web push in a stub browser: argv[2] = wwwroot/js/k, argv[3] = mode.
//   refused-<status>: notify-push.js on a granted page whose browser already holds a subscription; the server answers the re-post with <status>.
//   signout-with / signout-none / signout-twice: the sign-out handler of pwa.js with and without a browser subscription, and a double click.
const vm = require('vm');
const fs = require('fs');
const path = require('path');
const dir = process.argv[2];
const mode = process.argv[3];
const fail = m => { console.error('FAIL: ' + m); process.exit(1); };
const ok = (c, m) => { if (!c) fail(m); };
const sleep = ms => new Promise(r => setTimeout(r, ms));

function el(extra) {
  const listeners = {};
  return Object.assign({ hidden: false, textContent: '', dataset: {}, listeners, addEventListener(t, f) { listeners[t] = f; } }, extra);
}

async function notifyPush(status) {
  const states = ['ios', 'unsupported', 'site-off', 'blocked', 'on', 'ask'].map(s => el({ dataset: { pushState: s }, hidden: true }));
  const statusEl = el({ hidden: true });
  const msgs = { failed: 'Could not turn alerts on' };
  const card = el({
    dataset: { pushSubscribe: '/s', pushConfig: '/c', pushUnsubscribe: '/u', pushTest: '/t' },
    querySelectorAll: () => states,
    querySelector(q) {
      if (q === '[data-push-status]') return statusEl;
      const m = /data-push-msg="(\w+)"/.exec(q);
      if (m) return el({ textContent: msgs[m[1]] || m[1] });
      if (q.includes('RequestVerificationToken')) return el({ value: 't' });
      return el();
    },
  });
  const sub = { endpoint: 'https://fcm.googleapis.com/x', toJSON() { return { endpoint: this.endpoint, keys: { p256dh: 'k', auth: 'a' } }; } };
  const posted = [];
  const ctx = {
    document: { querySelector: () => card },
    navigator: {
      userAgent: 'Chrome', platform: 'Win32', maxTouchPoints: 0,
      serviceWorker: { ready: Promise.resolve({ pushManager: { getSubscription: () => Promise.resolve(sub), subscribe: () => Promise.resolve(sub) } }) },
    },
    Notification: { permission: 'granted' },
    PushManager: {},
    atob, Uint8Array, Promise, JSON, String, Array, Error, console, setTimeout,
    location: { assign() {} },
    fetch: (u, o) => {
      if (u === '/c') return Promise.resolve({ ok: true, json: () => Promise.resolve({ enabled: true, publicKey: 'AQAB' }) });
      posted.push(u);
      return Promise.resolve({ ok: status < 400, status });
    },
  };
  ctx.window = ctx;
  vm.runInNewContext(fs.readFileSync(path.join(dir, 'notify-push.js'), 'utf8'), ctx);
  await sleep(100);
  const shown = states.filter(s => !s.hidden).map(s => s.dataset.pushState);
  ok(posted.includes('/s'), 'the visit re-posts the subscription');
  return { shown, status: statusEl.hidden ? '' : statusEl.textContent };
}

// pwa.js holds the sign-out form and imports pwa-signout.js. A vm script has no import(), so the harness swaps it for a loader that
// runs the module's source in the same stub browser (its one export becomes the returned object).
async function signOut(withSub, clicks = 1) {
  const listeners = {};
  const appended = [];
  const form = {
    tagName: 'FORM', dataset: {}, submitted: 0, action: 'https://site.test/signout',
    appendChild: c => appended.push(c),
    submit() { this.submitted++; },
  };
  let prevented = 0;
  const imports = [];
  const ctx = {
    addEventListener: (t, f) => { listeners[t] = f; },
    document: { createElement: () => ({}) },
    navigator: {
      serviceWorker: {
        register: () => Promise.resolve(),
        getRegistration: () => Promise.resolve({ pushManager: { getSubscription: () => Promise.resolve(withSub ? { endpoint: 'https://fcm.googleapis.com/mine' } : null) } }),
      },
    },
    PushManager: {}, Promise, setTimeout, console,
    __import: name => {
      ok(name === './pwa-signout.js', 'imports ' + name);
      const src = fs.readFileSync(path.join(dir, 'pwa-signout.js'), 'utf8').replace('export async function signOut', 'async function signOut');
      const p = Promise.resolve(vm.runInContext(src + '\n({ signOut });', ctx));
      imports.push(p);
      return p;
    },
  };
  ctx.window = ctx;
  vm.createContext(ctx);
  const pwa = fs.readFileSync(path.join(dir, 'pwa.js'), 'utf8').replace(/\bimport\(/g, '__import(');
  vm.runInContext(pwa, ctx);
  for (let i = 0; i < clicks; i++) listeners.submit({ target: form, preventDefault() { prevented++; } });
  ok(imports.length === 1, 'the sign-out module is loaded once, got ' + imports.length);
  await Promise.all(imports);
  await sleep(50);
  return { prevented, submitted: form.submitted, appended };
}

(async () => {
  if (mode === 'refused-ok') {
    // Checked before the refused-<status> branch: 'ok' is no status number and would land there as a refusal.
    const r = await notifyPush(200);
    ok(r.shown.join() === 'on', 'accepted keeps it on, got ' + r.shown);
    ok(r.status === '', 'and says nothing, got ' + r.status);
  } else if (/^refused-\d+$/.test(mode)) {
    const refused = await notifyPush(parseInt(mode.slice(8), 10));
    if (mode === 'refused-429') ok(refused.shown.join() === 'on', '429 keeps the card on, got ' + refused.shown);
    else {
      ok(refused.shown.join() === 'ask', 'a refusal turns the card back to ask, got ' + refused.shown);
      ok(refused.status === 'Could not turn alerts on', 'and says it failed, got ' + refused.status);
    }
  } else if (mode === 'signout-with') {
    const r = await signOut(true);
    ok(r.prevented === 1 && r.submitted === 1, 'the form is held once, then submitted');
    ok(r.appended.length === 1 && r.appended[0].name === 'pushEndpoint' && r.appended[0].value === 'https://fcm.googleapis.com/mine', 'the endpoint rides along');
  } else if (mode === 'signout-twice') {
    const r = await signOut(true, 2);
    ok(r.prevented === 2, 'the second click is held too, so the form never posts without the endpoint');
    ok(r.submitted === 1 && r.appended.length === 1, 'one submit with the endpoint, got ' + r.submitted + '/' + r.appended.length);
  } else if (mode === 'signout-none') {
    const r = await signOut(false);
    ok(r.submitted === 1 && r.appended.length === 0, 'no subscription: plain submit');
  } else fail('mode ' + mode);
  console.log('ok');
})().catch(e => fail(String(e && e.stack || e)));
