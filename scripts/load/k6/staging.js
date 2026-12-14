// k6 load test for the staging site (stage 1's exit check). Run it with scripts/load/run-on-server.sh, ON the Oracle
// server, inside Docker, against the app-staging container over the compose network. Nothing here is meant to run from a PC.
//
// What it does: ramps up to VUS visitors (default 300), holds, ramps down. Each visitor reads the pages in pages.txt with a
// short pause between page views, in English or Arabic (half and half, by the site's culture cookie), signed out or, when an
// accounts file is given, signed in with the password sign-in of a test account on staging. It only reads (GET), and signs in.
//
// Settings come from environment variables (run-on-server.sh sets them); every one has a default, so `k6 inspect` works bare.
import http from 'k6/http';
import exec from 'k6/execution';
import { check, sleep } from 'k6';
import { Counter, Rate, Trend } from 'k6/metrics';

const BASE = (__ENV.BASE_URL || 'http://app-staging:8080').replace(/\/+$/, '');
const VUS = int('VUS', 300);
const RAMP_UP = __ENV.RAMP_UP || '20s';
const HOLD = __ENV.HOLD || '60s';
const RAMP_DOWN = __ENV.RAMP_DOWN || '10s';
const THINK_MIN = num('THINK_MIN_S', 1);
const THINK_MAX = num('THINK_MAX_S', 3);
const ARABIC_PERCENT = int('ARABIC_PERCENT', 50);
const SIGNED_IN_PERCENT = int('SIGNED_IN_PERCENT', 30); // of visitors; used only when the accounts file has accounts
const SPREAD_ADDRESSES = (__ENV.SPREAD_ADDRESSES || '1') !== '0';

// Pass marks (decisions.md, 2026-12-14). The run script adds the server marks (memory, processor, live site's health).
const MAX_ERROR_RATE = num('PASS_MAX_ERROR_RATE', 0.01);
const MAX_REFUSED_RATE = num('PASS_MAX_REFUSED_RATE', 0.01);
const P95_STORED_MS = int('PASS_P95_STORED_MS', 800);
const P95_ANY_MS = int('PASS_P95_ANY_MS', 2000);
const MIN_SIGNIN_RATE = num('PASS_MIN_SIGNIN_RATE', 0.99);
const MIN_LANGUAGE_RATE = num('PASS_MIN_LANGUAGE_RATE', 0.99);

function int(name, fallback) {
  const v = parseInt(__ENV[name], 10);
  return Number.isFinite(v) ? v : fallback;
}
function num(name, fallback) {
  const v = parseFloat(__ENV[name]);
  return Number.isFinite(v) ? v : fallback;
}

// "class path" lines; "email:password" lines. A missing accounts file means signed-out only.
function readLines(path) {
  return open(path)
    .split(/\r?\n/)
    .map((l) => l.trim())
    .filter((l) => l && !l.startsWith('#'));
}
const PAGES = readLines(__ENV.PAGES_FILE || './pages.txt').map((l) => {
  const [cls, path] = l.split(/\s+/);
  return { cls, path };
});
let ACCOUNTS = [];
if (__ENV.ACCOUNTS_FILE) {
  try {
    ACCOUNTS = readLines(__ENV.ACCOUNTS_FILE)
      .map((l) => {
        const i = l.indexOf(':');
        return i > 0 ? { email: l.slice(0, i), password: l.slice(i + 1) } : null;
      })
      .filter(Boolean);
  } catch (e) {
    ACCOUNTS = [];
  }
}
const SIGNED_IN_ON = ACCOUNTS.length > 0 && SIGNED_IN_PERCENT > 0;

const errors = new Rate('site_errors'); // 5xx or no answer
const refused = new Rate('site_refused'); // 429: the site's own rate limit, which means the test is measuring the limit
const badStatus = new Rate('site_unexpected_status'); // 4xx other than 429: a wrong path in pages.txt, or a lost sign-in
const signinOk = new Rate('signin_ok');
const languageOk = new Rate('language_ok'); // a 200 page came back in the visitor's language (<html lang="ar..." or "en...")
const storedMs = new Trend('stored_page_ms', true);
const anyMs = new Trend('any_page_ms', true);
const pageViews = new Counter('page_views');

export const options = {
  noCookiesReset: true, // a visitor keeps its language and sign-in across page views
  discardResponseBodies: false,
  scenarios: {
    visitors: {
      executor: 'ramping-vus',
      startVUs: 0,
      stages: [
        { duration: RAMP_UP, target: VUS },
        { duration: HOLD, target: VUS },
        { duration: RAMP_DOWN, target: 0 },
      ],
      gracefulRampDown: '10s',
    },
  },
  thresholds: Object.assign(
    {
      site_errors: [`rate<${MAX_ERROR_RATE}`],
      site_refused: [`rate<${MAX_REFUSED_RATE}`],
      site_unexpected_status: [`rate<${MAX_ERROR_RATE}`],
      stored_page_ms: [`p(95)<${P95_STORED_MS}`],
      any_page_ms: [`p(95)<${P95_ANY_MS}`],
      language_ok: [`rate>${MIN_LANGUAGE_RATE}`],
    },
    SIGNED_IN_ON ? { signin_ok: [`rate>${MIN_SIGNIN_RATE}`] } : {}
  ),
  summaryTrendStats: ['avg', 'med', 'p(90)', 'p(95)', 'p(99)', 'max'],
};

// Refuse to run against anything that is not the staging copy: its pages carry data-staging="true" (the STAGING strip).
export function setup() {
  const res = http.get(`${BASE}/`, { headers: forwardHeaders(0), tags: { name: 'setup' } });
  if (res.status !== 200 || !String(res.body).includes('data-staging="true"')) {
    exec.test.abort(`${BASE}/ did not answer as the staging site (status ${res.status}); refusing to load it.`);
  }
  return { signedInAccounts: ACCOUNTS.length };
}

// ---- per visitor state (module scope is per VU) ----
let visitor = null;

function forwardHeaders(id) {
  // The app trusts these headers only from the compose network (ForwardedHeaders__KnownNetworks), where this container is.
  // Proto https is what Cloudflare's tunnel sends, and the site's cookies are Secure. A distinct address per visitor makes the
  // per-address rate limit see many visitors, as it would on the live site, instead of one.
  const h = { 'X-Forwarded-Proto': 'https', 'User-Agent': 'k6-load-test (staging)' };
  if (SPREAD_ADDRESSES) {
    const n = id + 1;
    h['X-Forwarded-For'] = `10.${(n >> 16) & 255}.${(n >> 8) & 255}.${n & 255}`;
  }
  return h;
}

// k6's cookie jar will not send a Secure cookie over http, so cookies the site sets are copied in as plain ones.
function adoptCookies(jar, res) {
  for (const name of Object.keys(res.cookies || {})) {
    const c = res.cookies[name][0];
    if (c && c.value) jar.set(BASE, name, c.value);
  }
}

function antiforgery(html) {
  const a = /name="__RequestVerificationToken"[^>]*value="([^"]+)"/.exec(html);
  if (a) return a[1];
  const b = /value="([^"]+)"[^>]*name="__RequestVerificationToken"/.exec(html);
  return b ? b[1] : null;
}

function signIn(v) {
  const acct = ACCOUNTS[(v.id - 1) % ACCOUNTS.length];
  const form = http.get(`${BASE}/signin`, { headers: v.headers, tags: { name: '/signin' } });
  adoptCookies(v.jar, form);
  const token = antiforgery(String(form.body));
  if (form.status !== 200 || !token) return false;
  const post = http.post(
    `${BASE}/signin/password`,
    { email: acct.email, password: acct.password, returnUrl: '/', __RequestVerificationToken: token },
    { headers: v.headers, redirects: 0, tags: { name: '/signin/password' } }
  );
  adoptCookies(v.jar, post);
  return post.status >= 300 && post.status < 400 && !!(post.cookies && post.cookies['.KingshotUtils.User']);
}

function startVisitor() {
  const id = exec.vu.idInTest;
  const v = {
    id,
    jar: http.cookieJar(),
    headers: forwardHeaders(id),
    arabic: id % 100 < ARABIC_PERCENT,
    signedIn: false,
  };
  const lang = v.arabic ? 'ar' : 'en';
  v.jar.set(BASE, '.AspNetCore.Culture', `c%3D${lang}%7Cuic%3D${lang}`);
  if (SIGNED_IN_ON && (id * 37) % 100 < SIGNED_IN_PERCENT) {
    v.signedIn = signIn(v);
    signinOk.add(v.signedIn);
  }
  return v;
}

export default function () {
  if (!visitor) visitor = startVisitor();
  const pages = PAGES.filter((p) => p.cls !== 'signedin' || visitor.signedIn);
  const page = pages[Math.floor(Math.random() * pages.length)];
  // A signed-in page is read without following redirects: a lost sign-in answers with a redirect to the sign-in page, and that
  // redirect is absolute and https (the forwarded proto), which k6 could not follow over the plain compose network.
  const signedInPage = page.cls === 'signedin';
  const res = http.get(`${BASE}${page.path}`, {
    headers: visitor.headers,
    redirects: signedInPage ? 0 : 10,
    tags: { name: page.path, lang: visitor.arabic ? 'ar' : 'en', who: visitor.signedIn ? 'in' : 'out' },
  });
  pageViews.add(1);
  const isRefused = res.status === 429;
  const isError = res.status === 0 || res.status >= 500;
  refused.add(isRefused);
  errors.add(isError);
  const lostSignIn = signedInPage && res.status >= 300 && res.status < 400;
  badStatus.add(!isRefused && !isError && (res.status >= 400 || lostSignIn));
  if (!isRefused && !isError) {
    anyMs.add(res.timings.duration);
    if (page.cls === 'stored') storedMs.add(res.timings.duration);
  }
  if (res.status === 200) {
    const m = /<html[^>]*\slang="([a-zA-Z]+)/.exec(String(res.body));
    languageOk.add(!!m && m[1].toLowerCase() === (visitor.arabic ? 'ar' : 'en'));
  }
  check(res, { 'page answered': (r) => r.status > 0 && r.status < 500 });
  sleep(THINK_MIN + Math.random() * Math.max(0, THINK_MAX - THINK_MIN));
}
