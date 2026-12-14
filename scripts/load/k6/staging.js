// k6 load test for the staging site (stage 1's exit check). Run it with scripts/load/run-on-server.sh, ON the Oracle
// server, inside Docker, against the app-staging container over the compose network. Nothing here is meant to run from a PC.
//
// What it does: ramps up to VUS visitors (default 300), holds, ramps down. Each visitor reads the pages in pages.txt with a
// short pause between page views, in English or Arabic (half and half, by the site's culture cookie), signed out or, when an
// accounts file is given, signed in with the password sign-in of a test account on staging. It only reads (GET), and signs in.
// The site is behind the sign-in wall (staging has it on, like live): a signed-out visitor reads only the pages that open
// signed out (classes entry and public in pages.txt) and, now and then, a gated page, whose expected answer is the redirect
// to /signin (a "wall check", counted as expected, not as an error). Signed-in visitors read the gated pages and public ones.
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
// Share of visitors that sign in; used only when the accounts file has accounts. The site's rate limiter keys a signed-in
// visitor by account AND address (RateKeys + LiveApiRateLimiting.MinuteLimiter), and a signed-out one by address; every visitor
// sends its own address (SPREAD_ADDRESSES), so each visitor has its own bucket whatever the number of accounts: about 30
// requests a minute (1-3 s pause) against the 600 set on staging (docs/testing/load-test.md).
const SIGNED_IN_PERCENT = int('SIGNED_IN_PERCENT', 30);
const SIGNED_OUT_GATED_PERCENT = int('SIGNED_OUT_GATED_PERCENT', 10); // of a signed-out visitor's page views: a gated page, to see the wall hold
const PER_VISITOR_LIMIT_PER_MIN = int('PER_VISITOR_LIMIT_PER_MIN', 600); // staging's per-visitor limit; only used for the warning in setup
const SPREAD_ADDRESSES = (__ENV.SPREAD_ADDRESSES || '1') !== '0';

// Pass marks (decisions.md, 2026-12-14). The run script adds the server marks (memory, processor, live site's health).
const MAX_ERROR_RATE = num('PASS_MAX_ERROR_RATE', 0.01);
const MAX_REFUSED_RATE = num('PASS_MAX_REFUSED_RATE', 0.01);
const P95_STORED_MS = int('PASS_P95_STORED_MS', 800);
const P95_ANY_MS = int('PASS_P95_ANY_MS', 2000);
const MIN_SIGNIN_RATE = num('PASS_MIN_SIGNIN_RATE', 0.99);
const MIN_LANGUAGE_RATE = num('PASS_MIN_LANGUAGE_RATE', 0.99);
const MIN_WALL_RATE = num('PASS_MIN_WALL_RATE', 0.99);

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
// Signed-out visitors exist unless everybody signs in; only they make wall checks.
const SIGNED_OUT_ON = !(SIGNED_IN_ON && SIGNED_IN_PERCENT >= 100);
const WALL_ON = SIGNED_OUT_ON && SIGNED_OUT_GATED_PERCENT > 0;
const GATED = PAGES.filter((p) => p.cls === 'stored' || p.cls === 'other'); // what a wall check may read
const OPEN = PAGES.filter((p) => p.cls === 'entry' || p.cls === 'public'); // what a signed-out visitor reads
const SIGNED_IN_READS = PAGES.filter((p) => p.cls !== 'entry'); // /signin sends a signed-in visitor home, so it is skipped

const errors = new Rate('site_errors'); // 5xx or no answer
const refused = new Rate('site_refused'); // 429: the site's own rate limit, which means the test is measuring the limit
const badStatus = new Rate('site_unexpected_status'); // 4xx other than 429: a wrong path in pages.txt, or a lost sign-in
const signinOk = new Rate('signin_ok');
const wallOk = new Rate('wall_ok'); // a signed-out read of a gated page answered 302 to /signin?returnUrl=... (the wall holds)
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
      any_page_ms: [`p(95)<${P95_ANY_MS}`],
      language_ok: [`rate>${MIN_LANGUAGE_RATE}`],
    },
    // Without signed-in visitors no stored page is read at all, so there is nothing for these two marks to measure.
    SIGNED_IN_ON ? { signin_ok: [`rate>${MIN_SIGNIN_RATE}`], stored_page_ms: [`p(95)<${P95_STORED_MS}`] } : {},
    WALL_ON ? { wall_ok: [`rate>${MIN_WALL_RATE}`] } : {}
  ),
  summaryTrendStats: ['avg', 'med', 'p(90)', 'p(95)', 'p(99)', 'max'],
};

// Refuse to run against anything that is not the staging copy: its pages carry data-staging="true" (the STAGING strip).
// Read on /signin: behind the sign-in wall a signed-out GET / is a 302 to /signin, and /signin opens signed out, in the layout
// that draws the strip.
export function setup() {
  const res = http.get(`${BASE}/signin`, { headers: forwardHeaders(0), tags: { name: 'setup' } });
  if (res.status !== 200 || !String(res.body).includes('data-staging="true"')) {
    exec.test.abort(`${BASE}/signin did not answer as the staging site (status ${res.status}); refusing to load it.`);
  }
  if (!SIGNED_IN_ON) {
    console.warn('no test accounts: only signed-out visitors run, which read just the public pages and the wall check; the stored-page response-time mark is not measured.');
  }
  // Requests a minute per visitor are about 60 / (average pause + a little for the answer); the pause is the only part we know.
  // The limiter's bucket is the address (signed out) or the account plus the address (signed in), so with an address per
  // visitor each visitor fills only its own bucket; without, every visitor shares the k6 container's address.
  const perVisitor = 60 / Math.max(0.1, (THINK_MIN + THINK_MAX) / 2);
  if (SPREAD_ADDRESSES) {
    console.log(`rate limit: one bucket per visitor, about ${Math.round(perVisitor)} requests a minute each (limit ${PER_VISITOR_LIMIT_PER_MIN}).`);
    if (perVisitor > PER_VISITOR_LIMIT_PER_MIN * 0.75) {
      console.warn('that is over 75% of the per-visitor limit: expect 429s. Lengthen the pause (THINK_MIN_S, THINK_MAX_S).');
    }
  } else {
    console.warn(`SPREAD_ADDRESSES=0: all ${VUS} visitors share one address, about ${Math.round(VUS * perVisitor)} requests a minute on its per-address limits; expect 429s.`);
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
  // A signed-out visitor reads the pages that open signed out, and now and then a gated one (the wall check). A signed-in
  // visitor reads every page but the sign-in page.
  const wallCheck = !visitor.signedIn && GATED.length > 0 && Math.random() * 100 < SIGNED_OUT_GATED_PERCENT;
  const pool = visitor.signedIn ? SIGNED_IN_READS : wallCheck ? GATED : OPEN;
  const page = pool[Math.floor(Math.random() * pool.length)];
  // A wall check and a signedin page are read without following redirects: the wall's answer is the redirect itself, and a lost
  // sign-in on a signedin page answers with one. Other pages follow them (/kvk may redirect to /kvk/<kingdom>).
  const noFollow = wallCheck || page.cls === 'signedin';
  const res = http.get(`${BASE}${page.path}`, {
    headers: visitor.headers,
    redirects: noFollow ? 0 : 10,
    tags: { name: page.path, lang: visitor.arabic ? 'ar' : 'en', who: visitor.signedIn ? 'in' : 'out', wall: wallCheck ? 'check' : 'read' },
  });
  pageViews.add(1);
  const isRefused = res.status === 429;
  const isError = res.status === 0 || res.status >= 500;
  refused.add(isRefused);
  errors.add(isError);
  let unexpected = false;
  if (wallCheck) {
    // Expected: exactly 302 to /signin?returnUrl=<the path, escaped> (SiteAccessHandler.Challenge; relative, but an origin in
    // front is allowed). Any other answer (a 200 means the wall is off here, another redirect is not the wall) is not what live does.
    const location = String(res.headers.Location || res.headers.location || '').replace(/^https?:\/\/[^/]+/i, '');
    const held = res.status === 302 && location === `/signin?returnUrl=${encodeURIComponent(page.path)}`;
    wallOk.add(held); // a refused, errored or lost wall check counts as not held, so it stays in the rate's denominator
    unexpected = !isRefused && !isError && !held;
  } else {
    // A signed-in visitor that lands on /signin or gets a redirect on a signedin page lost its sign-in.
    const lostSignIn =
      visitor.signedIn &&
      ((page.cls === 'signedin' && res.status >= 300 && res.status < 400) ||
        (res.status === 200 && String(res.url || '').includes('/signin') && !page.path.startsWith('/signin')));
    unexpected = !isRefused && !isError && (res.status >= 400 || lostSignIn);
    if (!isRefused && !isError) {
      anyMs.add(res.timings.duration);
      if (page.cls === 'stored') storedMs.add(res.timings.duration);
    }
    if (res.status === 200) {
      const m = /<html[^>]*\slang="([a-zA-Z]+)/.exec(String(res.body));
      languageOk.add(!!m && m[1].toLowerCase() === (visitor.arabic ? 'ar' : 'en'));
    }
  }
  badStatus.add(unexpected);
  check(res, { 'page answered': (r) => r.status > 0 && r.status < 500 });
  sleep(THINK_MIN + Math.random() * Math.max(0, THINK_MAX - THINK_MIN));
}
