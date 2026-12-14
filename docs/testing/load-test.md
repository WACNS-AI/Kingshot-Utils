# Load test of the staging site

This is stage 1's load check: a few hundred visitors at once on the busiest pages of the staging copy, signed out and
signed in, in English and Arabic. It runs **on the Oracle server, inside Docker, against the `app-staging` container over
the compose network**. Nothing about it runs from a PC, goes through Cloudflare, or touches the live site except one
health read (below). The pass marks are in `decisions.md`, entry "2026-12-14 · Stage 1 load test: the pass marks".

> The older `scripts/load/load.cs` (see [docs/ops/load-baseline.md](../ops/load-baseline.md)) is a small local-app check.
> It is not this test.

## What it does

`scripts/load/run-on-server.sh` starts one short-lived `grafana/k6` container on the same Docker network as `app-staging`:

- limited to `--cpus=0.5` and 768 MB, because staging shares the server's two processors with the live site;
- ramps to 300 visitors over 20 s, holds 60 s, ramps down over 10 s (about two minutes in all);
- every visitor reads a random page from `scripts/load/k6/pages.txt` every 1 to 3 seconds. **The site is behind the sign-in
  wall** (`requireSignIn`, on in staging as on live): a signed-out GET of `/`, `/kingdoms`, `/kvk`, `/schedule`,
  `/gift-codes`, `/intel` or `/account` answers 302 to `/signin?returnUrl=...`. So the pages are in classes:
  - `entry` and `public`: pages that open signed out (`/signin` and `/privacy`; the `[AllowAnonymous]` pages other than
    these can be switched off by a feature setting, and a 404 would count as an error, so they are left out). Signed-out
    visitors read only these; signed-in visitors read `/privacy` too, and skip `/signin` (it sends them home);
  - `stored` and `other`: the busiest gated pages: Home, kingdoms, KvK, schedule, gift codes, intel (all, players,
    alliances), read by signed-in visitors. About 10% of a signed-out visitor's page views (`SIGNED_OUT_GATED_PERCENT`) are
    a **wall check** instead: one of these pages read without following redirects, which must answer 302 to
    `/signin?returnUrl=...`; that is counted as expected, not as an error (mark `wall_ok`, below);
  - `signedin`: the account page, signed-in visitors only.
  Only current addresses: the old ones (`/players`, `/alliances`, `/scout`) are legacy redirects, and `/plans` is one
  whenever the plans page is off;
- half the visitors read Arabic and half English, by setting the site's language cookie (`.AspNetCore.Culture`);
- with an accounts file, 30% of the visitors sign in through the password sign-in first (one sign-in each, then they keep
  their cookie; the rate-limit arithmetic is under "Signed-in load" below); without it, everybody is signed out, which behind the wall
  reads almost nothing, so the script refuses to start unless `REQUIRE_SIGNED_IN=0`;
- each visitor sends its own address in `X-Forwarded-For`, and `X-Forwarded-Proto: https`, as the Cloudflare tunnel does. The
  app trusts those headers only from the compose network (`ForwardedHeaders__KnownNetworks__0` in `compose.yml`), which
  the k6 container is on. This makes the per-address rate limit see many visitors instead of one.

While it runs, the script samples the server every 3 s: `app-staging`'s memory and processor, the whole server's processor
and free memory, and how fast the **live** site's `/healthz` answers. At the end it prints k6's summary and a PASS or FAIL
line per server mark, then `LOAD TEST PASSED` or `LOAD TEST FAILED`. It exits 0 on a pass, 1 on a fail, 2 when it could not
start.

## What it never touches

- The live database and the live site's pages. The one read of the live site is `GET /healthz` on its container, every
  3 s, to show that staging does not slow it (the health page reads nothing but the commit and a database ping).
- Anything outside the server. Staging makes no outside calls (`Staging__Enabled=true` cuts MightPulse, the game, push,
  Discord, jobs and crawlers whatever the copied settings say), and the k6 container reaches only `app-staging` by name.
- Cloudflare, and every PC. No browser is involved: k6 sends plain HTTP requests.
- Writes of its own. Visitors only read pages (GET). The only POSTs are the sign-ins of the test accounts. The site itself
  still writes what any visit writes (the request log, the sign-in audit rows), on staging's own database only.
- Before sending anything the k6 script checks that the target's **sign-in page** (`/signin`) carries the STAGING strip
  (`data-staging="true"`) and stops if it does not; the shell script checks the same, so a wrong target cannot be loaded.
  It reads `/signin`, not `/`, because behind the wall a signed-out GET of `/` is a redirect with no strip; `/signin` opens
  signed out and is drawn in the shared layout, which carries the strip.

## Before the first run

1. **Get the files onto the server.** The repository is public and has no secrets:
   `git clone --depth 1 https://github.com/WACNS-AI/Kingshot-Utils /tmp/ku && cd /tmp/ku/scripts/load` (or copy the
   `scripts/load` folder over SSH). Docker pulls `grafana/k6` on the first run (set `K6_IMAGE` to pin another tag).
2. **Check the setup, sending no load:** `sudo ./run-on-server.sh --check`. It confirms `app-staging` is up, answers
   `/healthz` with its database, is marked STAGING (read on `/signin`), and that k6 parses the script.
3. **Signed-in visitors (required: behind the wall they are the only ones who read the real pages).** There is no staging-only test account feature, so:
   - On staging (behind Cloudflare Access), turn on password sign-in and sign-up in admin if they are off, and create
     ten test accounts (any name, an address you control or `@example.invalid`, a long random password).
   - On the server, write them to `/opt/kingshot/load-accounts.txt`, one `email:password` per line, `chmod 600`, owner root.
     The file is never in the repository, never printed, and is copied to a temporary folder only for the run.
   - The run refuses to start without the file (`REQUIRE_SIGNED_IN=1` is the default; `0` allows a signed-out-only run).
   Ten accounts spread the 90 sign-ins; the rate limit keys a signed-in visitor by account and address, so each visitor
   has its own bucket (see "Signed-in load").
4. **Raise staging's rate limits for the run** (staging only, in its admin, Settings, "Limits and deadlines"). The
   values the run was designed for: per visitor 600 requests a minute (`perIpPermitsPerMinute`), per address, site-wide, 6000
   (`globalPerIpPermitsPerMinute`) and searches 1200 (`suggestionPermitsPerMinute`, because three of the pages are the search
   page); see also `docs/ops/load-baseline.md`. The run reports
   answers refused with 429 as their own mark; if it fails on that mark, the test measured the limit, not the pages. The
   weekly refresh of staging from the backup puts the limits back.
5. Check there is nothing else heavy running (a backup, a restore drill). The script stops with exit 2 when the server has
   under 1 GB of memory available.

## Running it

```
cd /tmp/ku/scripts/load
sudo ./run-on-server.sh              # 300 visitors, about two minutes
sudo VUS=50 HOLD=20s ./run-on-server.sh   # a gentle first look
```

Settings (environment variables; defaults are the ruling's marks):

| Variable | Default | Meaning |
|---|---|---|
| `VUS`, `RAMP_UP`, `HOLD`, `RAMP_DOWN` | 300, 20s, 60s, 10s | Visitors at once and the stages |
| `K6_CPUS`, `K6_MEMORY` | 0.5, 768m | The k6 container's limits |
| `ARABIC_PERCENT`, `SIGNED_IN_PERCENT` | 50, 30 | Share of visitors reading Arabic, and signing in |
| `SIGNED_OUT_GATED_PERCENT` | 10 | Share of a signed-out visitor's page views that are a wall check (a gated page, expected 302 to `/signin`) |
| `PER_VISITOR_LIMIT_PER_MIN` | 600 | Staging's per-visitor limit; only used for the warning the script prints in setup |
| `THINK_MIN_S`, `THINK_MAX_S` | 1, 3 | Pause between a visitor's page views |
| `PASS_MAX_ERROR_RATE` | 0.01 | 5xx or no answer, and unexpected 4xx |
| `PASS_MAX_REFUSED_RATE` | 0.01 | 429 answers |
| `PASS_P95_STORED_MS`, `PASS_P95_ANY_MS` | 800, 2000 | Response time, 95th percentile |
| `PASS_MIN_SIGNIN_RATE` | 0.99 | Successful test sign-ins |
| `PASS_MIN_LANGUAGE_RATE` | 0.99 | Pages that came back in the visitor's language (`<html lang>`) |
| `PASS_MIN_WALL_RATE` | 0.99 | Wall checks that answered 302 to `/signin?returnUrl=...` |
| `PASS_MAX_HOST_CPU_AVG`, `PASS_MAX_HOST_CPU_PEAK`, `PASS_HOST_CPU_PEAK_PERCENTILE` | 80, 95, 90 | Whole server processor: the average of the samples, and the peak read as the 90th percentile of the samples (the busiest single sample is shown, not marked) |
| `PASS_MAX_APP_MEM_PERCENT` | 80 | `app-staging` peak memory, of its limit |
| `PASS_MAX_HOST_CPU_AVG`, `PASS_MAX_HOST_CPU_PEAK` | 80, 95 | Whole-server processor, percent |
| `PASS_MIN_FREE_MB` | 1024 | Lowest available server memory |
| `PASS_MAX_LIVE_HEALTH_MS` | 1000 | Slowest live `/healthz` |
| `ACCOUNTS_FILE`, `REQUIRE_SIGNED_IN` | `/opt/kingshot/load-accounts.txt`, 1 | The test accounts |
| `COMPOSE_DIR`, `K6_IMAGE`, `SAMPLE_SECONDS` | `/opt/kingshot`, `grafana/k6:1.0.0`, 3 | Where compose lives, the k6 image, sampling gap |

## Signed-in load (rate-limit arithmetic)

How the site's rate limiter keys a request (`Features/Access/RateKeys.cs`, `LiveApiRateLimiting.MinuteLimiter`): a
signed-out visitor by **address**; a signed-in visitor by **account and address** together (its own bucket at the limit x
the account's plan multiplier / 100), and also against an address ceiling (the limit x `rate.ip_ceiling_multiplier`, 5 by
default). The address is what `X-Forwarded-For` says, and every visitor sends its own, so **every visitor has its own
buckets**, signed in or not, however many accounts there are.

- A visitor with a 1 to 3 s pause (average 2 s) makes about 60 / 2 = 30 page views a minute (a little fewer, the answer
  takes time), against staging's raised per-visitor limit of 600 (5%) and the site-wide 6000 per address. The script prints
  this figure in setup and warns above 75% of `PER_VISITOR_LIMIT_PER_MIN`.
- So the number of accounts does not change the rate-limit picture: ten accounts are for the sign-in itself (90 sign-ins
  spread over ten accounts, not one), not for the limiter. If staging's default plan has a multiplier under 100%, the
  per-visitor bucket shrinks with it; at 30 a minute there is still room down to about 10%.
- `SPREAD_ADDRESSES=0` puts every visitor on the k6 container's one address: then the signed-out visitors share one
  bucket and every signed-in visitor shares one address ceiling, and the run measures the limit (the script warns).
- `SIGNED_IN_PERCENT` stays 30 (the ruling's mix); the limiter does not hold it down. The stored-page response-time mark is
  read only from signed-in visitors, and at 30% that is about 90 visitors, about 2700 page views a minute.

If the live site's health mark is missed, stop and lower `VUS` before anything else: live matters more than the test.

## Reading the result

- `site_errors`, `site_refused`, `site_unexpected_status`: shares of page views (5xx or none; 429; other 4xx, a lost
  sign-in, or a wall check that did not get the redirect).
- `wall_ok`: share of wall checks that answered 302 to `/signin?returnUrl=...`. New with the sign-in wall; a 200 here
  means the wall is off on staging, so the test is not mirroring live.
- `stored_page_ms` and `any_page_ms`: response times in ms with the whole page read; the marks are on p(95). Wall checks
  are in neither (a redirect says nothing about a page's speed). Since signed-out visitors read only the light public
  pages, `stored_page_ms` now comes from signed-in visitors alone, and is only measured when there are some.
- `signin_ok`: shown only when an accounts file was used.
- `language_ok`: share of 200 pages whose `<html lang>` matches the visitor's language, so a run that silently fell back to
  English (Arabic switched off on staging, a cookie the site ignored) fails instead of passing as half Arabic.
- Lines marked with a tick passed; an x is a crossed threshold. The server marks follow with PASS or FAIL each.
- Record the run (date, commit from `/healthz`, visitors, result, anything surprising) in the stage 1 notes; the first run
  is a calibration, and a missed mark is first a site problem, only then a mark problem (a new `decisions.md` entry).

## Pages to add

A new busy page goes into `scripts/load/k6/pages.txt` (`entry`, `public`, `stored`, `other` or `signedin`, then the path).
`entry` and `public` only for a page that really opens signed out (`[AllowAnonymous]`, always on). Only GET pages that do
not write anything.
