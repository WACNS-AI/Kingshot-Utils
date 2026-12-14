// features/feedback.js: a vote counts only when the server answered the 204 it sends for a stored vote. A 200 (a gate page rendered for a
// visitor who is no longer allowed, often after a redirect) stores nothing and must neither say thanks nor hide the prompt for the day.
const vm = require('vm');
const { bundle } = require('./module-bundle');
const root = process.argv[2];

async function vote(response) {
  const store = {};
  let submit = null;
  const buttons = [{ disabled: false, hidden: false }, { disabled: false, hidden: false }];
  const status = { textContent: '', getAttribute: n => (n === 'data-thanks' ? 'THANKS' : n === 'data-failed' ? 'FAILED' : null) };
  const prompt = { setAttribute() {} };
  const form = { hidden: false, hasAttribute: () => false, setAttribute() {}, getAttribute: n => (n === 'data-verdict-feedback' ? 'p1' : null), action: '/feedback/verdict',
    addEventListener: (t, f) => { if (t === 'submit') submit = f; },
    querySelector: s => (s === '[data-feedback-status]' ? status : s === '[data-feedback-prompt]' ? prompt : null), querySelectorAll: () => buttons };
  const doc = { querySelectorAll: () => [form], addEventListener() {} };
  const win = { localStorage: { getItem: k => store[k] ?? null, setItem: (k, v) => { store[k] = v; } }, fetch: () => Promise.resolve(response), FormData: function () { this.set = () => {}; } };
  win.fetch.length; win.document = doc;
  const ctx = { window: win, document: doc, fetch: win.fetch, FormData: win.FormData, JSON, Object, Date, console };
  vm.runInNewContext(bundle(root, ['features/feedback.js']), ctx);
  submit({ preventDefault() {}, submitter: null });
  for (let i = 0; i < 6; i++) await new Promise(r => setImmediate(r));
  return { stored: Object.keys(store).length > 0, text: status.textContent, enabled: buttons.every(b => !b.disabled && !b.hidden) };
}

(async () => {
  const fails = [];
  const ok = await vote({ ok: true, status: 204, redirected: false });
  if (!ok.stored || ok.text !== 'THANKS') fails.push('204: vote not shown as saved');
  const gate = await vote({ ok: true, status: 200, redirected: false });
  if (gate.stored || gate.text !== 'FAILED' || !gate.enabled) fails.push('200 gate page treated as saved');
  const redirected = await vote({ ok: true, status: 204, redirected: true });
  if (redirected.stored || redirected.text !== 'FAILED') fails.push('redirected answer treated as saved');
  const bad = await vote({ ok: false, status: 400, redirected: false });
  if (bad.stored || bad.text !== 'FAILED') fails.push('400 treated as saved');
  console.log(JSON.stringify({ fails }));
  process.exit(fails.length ? 1 : 0);
})();
