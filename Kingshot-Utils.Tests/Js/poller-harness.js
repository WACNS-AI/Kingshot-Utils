// Runs the site modules in a stub DOM with one waiting notice and drives the fetching poller by hand (timers are captured and fired by the
// test, fetch is scripted). Scenarios: a fetching notice that becomes ready (the page is swapped in), a Refresh press that is still
// updating (the page without the refreshed flag is swapped in and the address bar is cleaned), three failed page fetches (it gives
// up and shows the button), a notice that turns out not found (final text, no more polling), and a refresh answer that is pending
// handing over to the one poller. Prints one JSON line; exit code 0 on pass.
const fs = require('fs'); const vm = require('vm');
const { bundle } = require('./module-bundle');
// argv[2] is the site's wwwroot/js folder; the modules a page with this feature loads, as the layout would.
const src = bundle(process.argv[2], ["k/core.js", "features/poller.js", "features/refresh.js", "features/claim-run.js"]);
const none = { forEach() {} };
const flush = async () => { for (let i = 0; i < 6; i++) await new Promise(r => setImmediate(r)); };

function build(kind, href, script, opts = {}) {
  const log = { fetched: [], replaced: [], swapEvents: 0, timers: [], intervals: 0, reloaded: false };
  let nextTimer = 0;
  const state = { gone: false, statusCalls: 0 };
  // The notice: a fetching notice (data-problem="Pending") or the result of a Refresh press that is still updating.
  const attrs = kind === 'updating'
    ? { 'data-refresh-result': 'pending', 'data-fetching-key': 'player:governor:1', 'data-poll-seconds': '2', 'data-poll-max': '30', 'data-stalled-text': 'Reload later' }
    : { 'data-problem': 'Pending', 'data-fetching-key': 'player:governor:1', 'data-poll-seconds': '2', 'data-poll-max': '30',
        'data-stalled-text': 'Still waiting', 'data-notfound-text': 'Not found', 'data-unavailable-text': 'Unavailable' };
  const text = { textContent: 'Fetching' };
  const button = { hidden: true, addEventListener() {} };
  const classes = new Set(['notice--wait']);
  const notice = {
    getAttribute: n => (n in attrs ? attrs[n] : null), hasAttribute: n => n in attrs, setAttribute: (n, v) => { attrs[n] = String(v); },
    querySelector: s => (s === '.notice-text' && kind !== 'updating' ? text : s === '[data-reload]' && kind !== 'updating' ? button : null),
    classList: { add: c => classes.add(c), remove: c => classes.delete(c) },
  };
  if (kind === 'updating') notice.textContent = 'Updating'; // the message is the text itself
  const waiting = () => !state.gone && (attrs['data-problem'] === 'Pending' || ('data-refresh-result' in attrs));
  const cardAttrs = { 'data-claim-run': '5', 'data-claim-status': 'running', 'data-poll-seconds': '3', 'data-claim-done': 'card' };
  const card = { id: 'gift-card', getAttribute: n => (n in cardAttrs ? cardAttrs[n] : null), querySelector: () => null };
  const listeners = {};
  const main = { _html: '<old>', removeAttribute() {}, setAttribute() {}, querySelectorAll: () => none, querySelector: () => null };
  Object.defineProperty(main, 'innerHTML', { get() { return this._html; }, set(v) { this._html = v; state.gone = true; } });
  const doc = {
    readyState: 'complete', hidden: !!opts.hidden,
    documentElement: { lang: 'en', getAttribute: n => (n === 'data-lowdata-poll' && opts.lowPoll ? String(opts.lowPoll) : null), hasAttribute: n => n === 'data-lowdata-pause-hidden' && !!opts.pauseHidden }, title: 'Old', body: { contains: n => n === notice && !state.gone },
    getElementById: id => (id === 'main' ? main : null),
    querySelector: s => {
      if (s.includes('retry-after')) return opts.retryMeta ? { getAttribute: n => (n === 'content' ? opts.retryMeta : null) } : null;
      if (s.includes('data-claim-run')) return opts.claim ? card : null;
      return s.includes('data-fetching-key') && waiting() ? notice : null;
    },
    querySelectorAll: s => (s.includes('data-problem="Pending"') && waiting() ? [notice] : none),
    addEventListener: (type, f) => { (listeners[type] = listeners[type] || []).push(f); },
    removeEventListener: (type, f) => { listeners[type] = (listeners[type] || []).filter(x => x !== f); },
    dispatchEvent: ev => { for (const f of listeners[ev.type] || []) { try { f(ev); } catch (e) { /* ignored, as a browser does */ } } return true; },
  };
  const win = { location: { href, pathname: '/players/1', search: href.includes('?') ? href.slice(href.indexOf('?')) : '', reload() { log.reloaded = true; }, assign: u => { log.assigned = u; } },
    history: { state: null, replaceState: (st, t, u) => { log.replaced.push(u); } },
    sessionStorage: { getItem: () => null, setItem() {}, removeItem() {} }, scrollX: 0, scrollY: 0, scrollTo() {}, addEventListener() {} };
  win.fetch = (url) => {
    log.fetched.push(url);
    if (url.startsWith('/claims/run/')) return Promise.resolve({ ok: true, json: () => Promise.resolve({ status: 'running', codes: [] }) });
    if (url.startsWith('/refresh/status')) {
      const s = script.status(++state.statusCalls);
      return s === 'error' ? Promise.reject(new Error('offline')) : Promise.resolve({ ok: true, json: () => Promise.resolve({ state: s }) });
    }
    return script.page(url);
  };
  win.DOMParser = function () { this.parseFromString = () => ({ title: 'New', getElementById: id => (id === 'main' ? { innerHTML: '<fresh>' } : null), querySelector: () => null, querySelectorAll: () => [] }); };
  const ctx = { window: win, document: doc, fetch: win.fetch, DOMParser: win.DOMParser, FormData: function () {}, URL, CustomEvent: function (type, init) { this.type = type; this.detail = init && init.detail; },
    setTimeout: (f, ms) => { const id = ++nextTimer; log.timers.push({ f, ms, id }); return id; },
    clearTimeout: id => { const i = log.timers.findIndex(t => t.id === id); if (i >= 0) log.timers.splice(i, 1); }, setInterval: () => { log.intervals++; return 0; },
    Intl, Date, Math, parseInt, isNaN, String, Promise, console };
  win.setTimeout = ctx.setTimeout; win.clearTimeout = ctx.clearTimeout;
  vm.runInNewContext(src, ctx);
  doc.addEventListener('ks:swapped', ev => { if (ev.detail === main) log.swapEvents++; });
  return { log, state, text, button, attrs, classes, main, doc, notice };
}

// Fires the next poll timer (the ones asked for with the notice's 2-second interval) and lets the replies run.
async function tick(h) {
  const i = h.log.timers.findIndex(t => t.ms === 2000);
  if (i < 0) return false;
  const [t] = h.log.timers.splice(i, 1);
  t.f();
  await flush();
  return true;
}

const pageOk = () => Promise.resolve({ ok: true, text: () => Promise.resolve('<html>') });
const pageFail = () => Promise.reject(new Error('offline'));
const pending = h => h.log.timers.some(t => t.ms === 2000);

(async () => {
  // 1. A fetching notice becomes ready: the page is fetched and swapped in, then nothing more is polled.
  const ready = build('fetching', 'https://x.test/players/1', { status: n => (n < 2 ? 'pending' : 'ready'), page: pageOk });
  const readyStarted = pending(ready);
  await tick(ready); const stillPolling = pending(ready); await tick(ready);
  const r1 = { started: readyStarted, stillPollingWhenPending: stillPolling, swapped: ready.main.innerHTML === '<fresh>', title: ready.doc.title, swapEvents: ready.log.swapEvents,
    pageUrl: ready.log.fetched[ready.log.fetched.length - 1], noMoreTimers: !pending(ready), replaced: ready.log.replaced.length };

  // 2. A Refresh press that is still updating, on the address the press redirected to: ready (or any end state) loads the page
  //    WITHOUT the refreshed flag, keeps the other query parameters, and cleans the address bar.
  const upd = build('updating', 'https://x.test/players/1?tab=a&refreshed=pending', { status: () => 'ready', page: pageOk });
  const updStarted = pending(upd);
  await tick(upd);
  const r2 = { started: updStarted, swapped: upd.main.innerHTML === '<fresh>', pageUrl: upd.log.fetched[upd.log.fetched.length - 1], replaced: upd.log.replaced.join(','), swapEvents: upd.log.swapEvents, noMoreTimers: !pending(upd) };
  const upd2 = build('updating', 'https://x.test/players/1?refreshed=pending', { status: n => (n < 2 ? 'pending' : 'unavailable'), page: pageOk });
  await tick(upd2); const updWaits = pending(upd2); await tick(upd2);
  const r2b = { waitsWhilePending: updWaits, swappedOnEnd: upd2.main.innerHTML === '<fresh>' };

  // 3. Three failed page fetches: it gives up with the notice's stalled text and shows the try-again button.
  const fail = build('fetching', 'https://x.test/players/1', { status: () => 'ready', page: pageFail });
  for (let i = 0; i < 8 && await tick(fail); i++) { /* until no timer is left */ }
  const r3 = { pageFetches: fail.log.fetched.filter(u => !u.startsWith('/refresh/status')).length, text: fail.text.textContent, buttonShown: fail.button.hidden === false, swapped: fail.main.innerHTML === '<fresh>', noMoreTimers: !pending(fail) };

  // 4. Not found: the notice's own final text, marked NotFound, the button shown, and no more polling.
  const nf = build('fetching', 'https://x.test/players/1', { status: () => 'notfound', page: pageOk });
  await tick(nf);
  const r4 = { text: nf.text.textContent, problem: nf.attrs['data-problem'], buttonShown: nf.button.hidden === false, errorTone: nf.classes.has('notice--error') && !nf.classes.has('notice--wait'), noMoreTimers: !pending(nf), pageFetches: nf.log.fetched.filter(u => !u.startsWith('/refresh/status')).length };

  // 5. Three failed status checks in a row: gives up the same way.
  const bad = build('fetching', 'https://x.test/players/1', { status: () => 'error', page: pageOk });
  for (let i = 0; i < 8 && await tick(bad); i++) { /* until no timer is left */ }
  const r5 = { statusCalls: bad.state.statusCalls, text: bad.text.textContent, buttonShown: bad.button.hidden === false };

  // 6. An updating message that never ends stops after its poll cap and shows its stalled text on itself.
  const long = build('updating', 'https://x.test/players/1?refreshed=pending', { status: () => 'pending', page: pageOk });
  // The default cap is 30 checks (data-poll-max); it keeps asking while pending and then stops.
  for (let i = 0; i < 40 && await tick(long); i++) { /* until no timer is left */ }
  const r6 = { checks: long.state.statusCalls, stalledText: long.notice.textContent, noMoreTimers: !pending(long) };

  // 7. Home with a claim run AND a section being fetched (the page also carries a retry-after meta): neither poller reloads the
  //    page, both run, and after the fetching poller swaps #main in the claim poller is wired up again (one timer, not two).
  const both = build('fetching', 'https://x.test/', { status: () => 'ready', page: pageOk }, { claim: true, retryMeta: '20' });
  const bothStart = { fetchTimer: both.log.timers.some(t => t.ms === 2000), claimTimer: both.log.timers.some(t => t.ms === 3000),
    reloadTimer: both.log.timers.some(t => t.ms === 20000), reloaded: both.log.reloaded };
  await tick(both);
  const r7 = { ...bothStart, swapped: both.main.innerHTML === '<fresh>', claimTimers: both.log.timers.filter(t => t.ms === 3000).length,
    fetchTimers: both.log.timers.filter(t => t.ms === 2000).length, reloadedAfter: both.log.reloaded, reloadTimerAfter: both.log.timers.some(t => t.ms === 20000) };

  // 8. Low-data mode (data-lowdata-poll="3"): the first check waits 6 seconds, not 2, and the cap of checks shrinks (30 / 3 = 10).
  const slow = build('fetching', 'https://x.test/players/1', { status: () => 'pending', page: pageOk }, { lowPoll: 3 });
  const slowFirst = slow.log.timers.map(t => t.ms).join(',');
  for (let i = 0; i < 40; i++) { const k = slow.log.timers.findIndex(t => t.ms === 6000); if (k < 0) break; const [t] = slow.log.timers.splice(k, 1); t.f(); await flush(); }
  const r8 = { first: slowFirst, checks: slow.state.statusCalls };

  // 9. Low-data mode with "pause while hidden": a hidden tab arms no timer; showing it again arms exactly one.
  const hid = build('fetching', 'https://x.test/players/1', { status: () => 'pending', page: pageOk }, { lowPoll: 3, pauseHidden: true, hidden: true });
  const hidStart = hid.log.timers.length;
  hid.doc.dispatchEvent({ type: 'visibilitychange' }); // still hidden: nothing happens
  const hidStill = hid.log.timers.length;
  hid.doc.hidden = false;
  hid.doc.dispatchEvent({ type: 'visibilitychange' });
  const r9 = { armedWhileHidden: hidStart + hidStill, armedAfterShown: hid.log.timers.map(t => t.ms).join(',') };

  // 10. Low-data mode, the tab hidden after a check was armed: the timer fires but asks nothing; showing the tab arms one check again.
  const late = build('fetching', 'https://x.test/players/1', { status: () => 'pending', page: pageOk }, { lowPoll: 3, pauseHidden: true });
  const lateArmed = late.log.timers.map(t => t.ms).join(',');
  late.doc.hidden = true;
  { const [t] = late.log.timers.splice(0, 1); t.f(); await flush(); }
  const lateHiddenCalls = late.state.statusCalls;
  const lateHiddenTimers = late.log.timers.length;
  late.doc.hidden = false;
  late.doc.dispatchEvent({ type: 'visibilitychange' });
  const r10 = { armed: lateArmed, callsWhileHidden: lateHiddenCalls, timersWhileHidden: lateHiddenTimers, armedAfterShown: late.log.timers.map(t => t.ms).join(',') };

  // Without the attribute nothing changes: scenarios 1 to 7 poll at 2000 ms.
  const out = { r1, r2, r2b, r3, r4, r5, r6, r7, r8, r9, r10 };
  console.log(JSON.stringify(out));
  const pass = r1.started && r1.stillPollingWhenPending && r1.swapped && r1.title === 'New' && r1.swapEvents === 1 && r1.pageUrl === 'https://x.test/players/1' && r1.noMoreTimers && r1.replaced === 0
    && r2.started && r2.swapped && r2.pageUrl === 'https://x.test/players/1?tab=a' && r2.replaced === 'https://x.test/players/1?tab=a' && r2.swapEvents === 1 && r2.noMoreTimers
    && r2b.waitsWhilePending && r2b.swappedOnEnd
    && r3.pageFetches === 3 && r3.text === 'Still waiting' && r3.buttonShown && !r3.swapped && r3.noMoreTimers
    && r4.text === 'Not found' && r4.problem === 'NotFound' && r4.buttonShown && r4.errorTone && r4.noMoreTimers && r4.pageFetches === 0
    && r5.statusCalls === 3 && r5.text === 'Still waiting' && r5.buttonShown
    && r7.fetchTimer && r7.claimTimer && !r7.reloadTimer && !r7.reloaded && r7.swapped && r7.claimTimers === 1 && r7.fetchTimers === 0 && !r7.reloadedAfter && !r7.reloadTimerAfter
    && r6.checks === 30 && r6.stalledText === 'Reload later' && r6.noMoreTimers
    && r8.first === '6000' && r8.checks === 10
    && r9.armedWhileHidden === 0 && r9.armedAfterShown === '6000'
    && r10.armed === '6000' && r10.callsWhileHidden === 0 && r10.timersWhileHidden === 0 && r10.armedAfterShown === '6000';
  process.exit(pass ? 0 : 1);
})();
