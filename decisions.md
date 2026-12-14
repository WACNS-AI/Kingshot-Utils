# Decisions

## 2026-12-14 · The load part of stage 1's exit check passed at 300 visitors at once
- Decided by: the owner's marks (two-tier processor ruling, same day); measured by the load test
- What: on the current code, 150, 200, 250, 275 and 300 visitors at once on the staging copy all passed every mark, 300
  twice (processor p90 about 85% of a 95% mark). The figures and method are in `docs/testing/load-results-2026-12-14.md`.
  The likely ceiling on this 2-core server is about 325 to 350 visitors at once; the account's free allowance has two
  more cores if it is ever needed.
- Still open for stage 1's exit: the owner's functional checklist on a phone and acceptance on the switch-on ledger.

## 2026-12-14 · I6 + J8: low-data mode per device, and a CI byte budget in a JSON file
- Decided by: the stage 1 lane (the owner delegates detail design)
- What:
  - The choice is per device: an HttpOnly cookie `k_lowdata` (`on` or `off`; Automatic removes it). No account column and
    no migration. An explicit cookie wins; without one the admin default `lowdata.default_mode` applies; Automatic
    means on exactly when the device sends `Save-Data: on`. Responses that depended on the header carry `Vary: Save-Data`.
  - Every cut is an admin switch in the `lowdata` settings group: `enabled`, `default_mode`, `cut_images`, `cut_fonts`,
    `cut_motion`, `poll_multiplier` (1 to 10), `pause_hidden_polling`.
  - Cuts: no avatar, game-art, hero or profile pictures (initials, names and the "view full image" link stay; brand
    marks, the sign-up QR and link previews stay); the device's own fonts and no font preloads; the aurora stays still
    (not hidden, per DESIGN.md), the page-transition script and `@view-transition` are off; fetching pollers wait
    `poll_multiplier` times longer (with fewer checks) and do not run while the tab is hidden.
  - The performance budget is `Kingshot-Utils.Tests/Budget/perf-budget.json` (gzip bytes of HTML, CSS and scripts and
    the preloaded font bytes per key route, +10% slack, and a 25% ratchet that fails when a saving is not written
    down). It is developer data, not a site setting. Server time stays with the Speed ceilings.
- Rejected: a database column for the choice (a migration for a per-device preference); a page-size cap in low-data
  mode (there is no single paging choke point; left as a follow-up); a second stopwatch test beside the Speed suite.
- Why: a visitor on a metered phone should be able to turn the heavy parts off, and a page should not quietly get heavier.
## 2026-12-14 · Load test processor marks: a sustained average and a high-percentile peak
- Decided by: the owner
- What: the load test's server processor check has two tiers. The average of the samples must stay at or below 80% (sustained
  load), and the peak, read as the 90th percentile of the 3-second samples, at or below 95%. The busiest single sample is
  printed for information and does not fail the run. Both limits and the percentile are variables of `run-on-server.sh`.
- Why: an average alone hides dangerous spikes; a single raw peak fails a run over a harmless one-sample burst. The first clean
  300-visitor run (2026-12-14) passed every visitor-facing mark with the average at 61% but one sample at 99.9%.
- Rejected: average only; the raw busiest sample as the mark.

## 2026-12-14 · Stage 1 load test: the pass marks
- Decided by: me, proposed for the owner's acceptance (the stage 1 plan says the marks are set when the test is written)
- What: `scripts/load/run-on-server.sh` runs a k6 container (CPU-limited to 0.5 processor, 768 MB) on the Oracle server
  against `app-staging` over the compose network, 300 visitors at once (20 s ramp, 60 s hold, 10 s ramp down), English
  and Arabic half and half, signed out and (with a test accounts file kept on the server) signed in. Ruling on the
  marks; the run fails when any one is missed:
  - **Errors:** at most 1% of page views answer 5xx or not at all; at most 1% answer 429 (the site's own rate limit, which
    would mean the test measures the limit, not the pages); at most 1% answer another 4xx or lose a sign-in.
  - **Speed:** 95 of 100 views of pages that read stored data answer within 800 ms; 95 of 100 views of any page within
    2000 ms. Measured inside the server's network with the whole page read, so it excludes Cloudflare and the phone.
  - **Sign-in:** at least 99% of the test sign-ins succeed (when an accounts file is present).
  - **Language:** at least 99% of the pages that answer 200 come back in the visitor's language (`<html lang>`), so the
    Arabic half is really Arabic.
  - **Server, sampled every 3 s during the run:** `app-staging` peaks at 80% or less of its 1 GB limit; the whole
    server's processor averages 80% or less and no sample passes 95%; available memory never falls under 1 GB;
    the live site's `/healthz` never takes over 1000 ms or goes unanswered (so staging cannot hurt live).
  - Every number is an environment variable of the script (defaults are the marks above), so a rerun can tighten or
    relax one without editing code; changing a default needs a new entry here.
- First run is a calibration: if the Arm server misses a mark, fix the site first; relax a mark only by a new entry here.
- Signed-in visitors: there was no staging-only test account, so the test signs in through the password sign-in with
  ten accounts the owner creates on staging (kept in `/opt/kingshot/load-accounts.txt` on the server, never in the
  repository; fewer would cross the per-account rate limit).
  Staging's rate limits are raised there in admin for the run (as `docs/ops/load-baseline.md` does); the weekly refresh
  from the backup puts them back. Every visitor sends its own address in `X-Forwarded-For` (trusted from the compose network
  only), so the per-address limit sees many visitors, as on the live site.
- Amendment (2026-12-14, same day, after the first look at the server): staging has the sign-in wall on, like live
  (`requireSignIn`), so a signed-out GET of `/`, `/kingdoms`, `/kvk`, `/schedule`, `/gift-codes`, `/intel` and `/account`
  answers 302 to `/signin?returnUrl=...`, and the first version of the test (which read `/` signed out and demanded the
  STAGING strip) refused to start. Changed: the STAGING check reads `/signin` (opens signed out, shared layout); the page
  list has classes for pages that open signed out (`/signin`, `/privacy`); signed-out visitors read only those, plus about
  10% wall checks (a gated page read without following redirects, expected 302 to `/signin?returnUrl=...`, counted as
  expected); signed-in visitors read the gated pages. A run with no accounts now refuses to start by default, because
  signed out it would read almost nothing.
  - Signed-in share stays 30%. Rate-limit arithmetic: the limiter keys a signed-out visitor by address and a signed-in one
    by account and address together (`RateKeys`, `LiveApiRateLimiting.MinuteLimiter`), and every visitor sends its own
    address, so each visitor has its own bucket: about 30 page views a minute (1 to 3 s pause) against staging's raised
    600 (5%), whatever the number of accounts; the script warns above 75%. Staging's limits for the run: per visitor 600,
    per address site-wide 6000, searches 1200.
  - Pass marks kept as they are. Two consequences, no mark changed: the stored-page response-time mark is now measured
    from signed-in visitors only (so it is only set when accounts exist; before, the signed-out half also fed it); and one
    mark is added, `wall_ok`: at least 99% of wall checks get the redirect to `/signin` (default `PASS_MIN_WALL_RATE`),
    since "the wall holds under load" is now part of what the signed-out half proves.
- Rejected: running it from a PC or through Cloudflare (measures the home connection and the tunnel, and Cloudflare
  would treat it as an attack); a bigger k6 allowance (staging shares two processors with the live site); marks on
  throughput (it depends on the think time we choose, not on the site).

## 2026-12-13 · Stage 1 proves the site ourselves; no MightPulse terms email; the data source is never named
- Decided by: the owner
- What:
  - Stage 1's exit check is no longer three alliances using the site for two weeks. The owner will not let anyone use
    the site before it has passed load testing and full functional testing. Stage 1 now ends when a load test on the
    staging site meets its pass marks, a full functional pass (browser journeys on every stage 0 page, phone and
    desktop, both languages, plus a written checklist per feature) is green, and the owner has accepted every stage 0
    feature on the switch-on ledger.
  - The three alliances, their two weeks and the usage baseline move to the start of stage 2, before anything else in it.
  - N8 is dropped: no email to MightPulse asking for written terms. The owner pays for the Premium API and considers
    that enough to show the data, including the public features that waited on it (SEO pages, recaps).
  - Text that visitors see never names where the data comes from. The data source status line (N6) says only that live
    updates are paused and how old the saved copy is. Admin-only pages may name it.
- Rejected: opening the site to three alliances with only stage 0's features and no load or functional testing.
- Why: the owner wants proof before outside users, and treats the data source as private.

## 2026-12-10 · P5: one CI retry, only for tests named in the flaky list
- Decided by: the roadmap review row P5 (built by the stage 1 lane)
- What: `docs/ops/flaky-tests.md` lists tests that failed and passed on re-run, with the cause. A unit shard whose
  failures are all named in its "Retried on CI" table gets one re-run of just those tests; if they pass, the shard
  passes and the job summary says so. Any unlisted failure still fails. The repository variable `TEST_RETRY_LISTED=false`
  turns the retry off. The same pull request fixes the first cause found: a data reset truncated the full-text search
  tables with stopwords on (live site too), and the test database pool kept such a table.
- Rejected: blanket retries (they hide real failures); a site setting or admin page (CI runs before any site exists);
  issue or message automation.

## 2026-12-09 · The server stays above Oracle's idle line with a memory holder, not Pay As You Go
- Decided by: the owner (Pay As You Go is not possible for them), replacing answer 1 of the roadmap review below
- What: an `idle-floor` container (#335, `deploy/oracle/idle-floor.py`) keeps the server's memory at about 25%,
  5 points above Oracle's 20% line for idle Always Free Arm servers. It holds only the gap: as the site and database
  grow it holds less, and nothing once they pass 25% on their own; it never holds more than `IDLE_FLOOR_MAX_MB`
  (2048) or its container limit. No network, next to no processor. `IDLE_FLOOR_TARGET_PERCENT=0` in `.env` turns it
  off. Measured after deploy: 3.0 of 11.9 GB (25.2%), was 19.2%.
- Risk accepted: it relies on Oracle's published idle rule staying as it is (processor, network and memory all under
  20% at the 95th percentile over 7 days). If Oracle changes the rule or how it measures memory, the server could
  still be reclaimed. The nightly R2 backups are the recovery path.
- Rejected: Pay As You Go (not possible for the owner); adding processor load (wastes the shared processors the site
  needs).

## 2026-12-09 · The roadmap review's eleven questions, answered
- Decided by: the owner ("go with all your suggested answers"), on the questions in section 7 of
  `docs/superpowers/specs/2026-12-09-roadmap-and-overhaul-review.md`
1. **Oracle account:** *(replaced the same day by the memory holder above: Pay As You Go is not possible.)* Upgrade
   to Pay As You Go before the free trial ends (around 2026-12-14), with a budget alert at 1 dollar. Why: after the trial an idle Always Free server can be reclaimed, and this one is under all of Oracle's
   idle lines; Always Free resources stay free after the upgrade. The owner does this in the Oracle console.
2. **Stages replace quarters.** The roadmap's section 5 is now stages 0 to 4, each ending on a check made on the live
   site, however long it takes. Rejected: keeping calendar quarters (building outran them in three days).
3. **Hold stages 2 to 4** until stage 0 is accepted and stage 1 has run two weeks. Platform work and fixes continue.
4. **"Done" means live and accepted:** on the live site and switched on, accepted by the owner on a phone in English
   and Arabic, counted in the usage counts, in the privacy catalog if it stores anything about a person, and
   configurable in admin. Merged is not done.
5. **The three stage-1 alliances:** the owner picks them, at least one that reads Arabic and one that reads English.
   Still open: the names.
6. **Staging site:** yes, in stage 1, as designed in the review's "P2 in detail": its own `kingshot_staging`
   database and MySQL user, an `app-staging` container that cannot reach MightPulse or message real people, behind
   Cloudflare Access, refreshed weekly from the nightly backup (which doubles as the restore drill).
7. **MySQL 8.4:** yes, in stage 1, after a restore drill and a boot-disk backup taken just before.
8. **Telegram or Discord bot first:** ask the stage-1 alliances which chat app they use; build that bot first.
9. **Public API foundation (G8):** on hold until someone asks for it and MightPulse's terms allow it. Rejected:
   building it disabled (code nobody can use still needs upkeep).
10. **MightPulse terms:** ask now, in writing, what may be republished and how to credit it, before any public recap,
    SEO page or API. The owner sends the email.
11. **Deploy secrets and alarms:** move the deploy secrets to a protected GitHub "production" environment (the owner
    moves them; the workflow change is one line), and add free Oracle alarms for the server stopping, the disk over
    80% and the processor over 90% for an hour.
- Also accepted with these: the overhaul plan's corrections (its section 7 replaced by the stages, Home built first
  among what is left, the sign-in wall stated plainly with the preview as the public face) and the Q1 index corrected
  to match main.

## 2026-12-08 · How a gift-code source's expiry updates a code the site already has
- Decided by: Claude, from the owner's rules for the kingshot.net API source
- Why: a source's expiry now updates a known queued or listed code, not only one that had none. A specific date replaces
  none or a different day; a source's "no expiry" never clears a date; a date the owner typed is never overridden
  (`gift_codes.expiry_origin` records 'owner' or 'source'; every date set before it existed counts as the owner's,
  since the owner could re-add a source's code with their own date without changing its origin). A listed
  code changes only for a source allowed to publish (trusted, or "publish everything"), the same rule that lets a source
  put codes on the list; an untrusted source may change only a queued code. Two dates on the same day keep the earlier,
  so a page that names only the day and an API with the exact time settle instead of swapping every run. A past date
  is applied like any other and the run's expiry step marks the code expired; a past date for a code the site has
  never seen is still ignored, as before.
- Changed: an untrusted source used to be able to fill a missing expiry on a listed code; it no longer touches listed
  codes.
- Rejected: letting any source replace any date (two sources disagreeing would swap the date every run, and an
  untrusted page could end a published code).

## 2026-11-16 · Our files are versioned by their contents and cached for a year
- Decided by: the owner asked for cache-busting on new uploads; Claude chose the method
- Why: every local file a page links (CSS, JS, fonts, icons, the logo, the link-preview image, the manifest's icons)
  gets `?v=<hash of the file>` from `asp-append-version` / `IFileVersionProvider`. A changed file gets a new URL on the
  next page load, an unchanged one keeps its URL, and nobody has to bump a number. A request carrying `v` is answered
  with `Cache-Control: public, max-age=31536000, immutable` (Security/VersionedAssetCaching.cs); without `v` the default
  short cache stays, so a bookmarked or crawled file can never get stuck.
- Rejected: a hand-typed release stamp (`?v=2022.09.4`, as in the owner's company project): it changes every file's
  URL on every release, and a forgotten bump leaves users on old files.

## 2026-11-15 · Test databases are pooled and reset, not copied fresh per test
- Decided by: Claude, default
- Why: measured on the owner's PC, copying the template's tables into a new database took as long as running the
  migrations (about 2.6 s both: the cost is creating InnoDB tables on Windows, not the migration SQL), and dropping took
  another 0.85 s. Resetting a used database (DELETE rows, put the seeded rows back, restore AUTO_INCREMENT) takes about
  70 ms. A database whose schema a test changed is dropped, not reused, so each test still starts from exactly the
  migrated schema.
- Rejected: CREATE TABLE ... LIKE copies (no faster, and LIKE leaves out foreign keys); mysqldump (an external tool,
  no faster); sharing one booted SiteFactory between tests (tests set their own config and services, so it would
  weaken isolation).
- Rests on: the measurements in PR "test: faster suite".

## 2026-11-15 · The template database is named kingshot_test_tmpl_<hash>
- Decided by: Claude, default
- Why: the test server's MySQL user is only granted kingshot_test_% databases. The hash covers every migration's name
  and text, so a branch with different migrations gets its own template and a stale one is never used.
  SiteFactory refuses to boot against a template.
- Rejected: a kingshot_tmpl_ prefix (access denied for the test user).
- Rests on: the test user's grants.

## 2026-11-15 · Leftover test databases are found by a lease, not dropped wholesale
- Decided by: Claude, default
- Why: test processes from other worktrees share the server, so "drop every kingshot_test_% at start" would break a
  run in progress. Each test process holds a MySQL named lock (GET_LOCK, named after the database) on every database it
  made, on one unpooled connection; the lock ends with the process however it ends. At start, a run drops every
  database of this kind whose lock is free. Older-style kingshot_test_<guid> databases (made by code still on other
  branches) have no lease, so they are dropped only when their tables are over 3 hours old, and an empty one is left
  (it may belong to a factory that has not booted yet). Templates are kept (small, and other branches use theirs).
- Rejected: dropping everything at start (breaks parallel runs); age alone for the new databases (pooled databases
  would sit around for hours, and a long run could lose its own).
- Rests on: several agents running tests on the same PC at once; MySQL 8 allowing many named locks per connection.

## 2026-11-15 · Copied tables are created with stopwords off
- Decided by: Claude, default
- Why: 0015_search_index creates its ngram full-text indexes with innodb_ft_enable_stopword = OFF. InnoDB fixes that
  setting into the index when the index is created, and SHOW CREATE TABLE does not show it, so a copy made with the
  default lost matches on names like "a" (SearchTests caught it). Copies use the same setting, and the template build
  stops with an error naming the file if a later migration creates a full-text index without it. A used full-text
  table is dropped and recreated on reset rather than emptied, because InnoDB keeps deleted rows in the index.
- Rejected: reading the setting back from INNODB_FT_CONFIG (needs a global variable and privileges the test user lacks).
- Rests on: 0015 being the only full-text migration today.

## 2026-11-16 · The four UX-review decisions (owner's answers)
- Decided by: the owner
1. **"You" block on home: link without proof, plus claims with proof.** Any signed-in account can link a governor ID
   (shown as "Your player", never "verified"). If another account already holds the ID, a second user can claim it by
   opening a ticket with a screenshot of their own in-game Governor Profile showing the ID; an admin reviews it and
   moves the ID if the proof holds.
2. **Quiet members on every roster: snapshot every alliance the crawler reads** (not just watched ones).
3. **Weld out of the alliance series colours**, replaced by another neutral wool; some alliances change colour once.
4. **Gift-code status pages need sign-in**, shown only to the account that holds the governor ID.
- Details (owner, same day):
  - Claims: the current holder keeps the ID while a claim is open. A claimant can file a ticket on the site, or
    contact the owner in-game; the site shows the owner's governor ID (set in admin) so they know whom to message.
  - Proof: the screenshot must show own-profile markers (rename pencil; Skins/Squad/Settings buttons), and the site
    issues a short code that the claimant sends in-game to the owner. The admin matches the code before approving.
    Other admins reviewing claims waits until their role in the system is decided.
  - Existing auto-redeem sign-ups: source 'self' must re-register while signed in; rows the owner added ('owner',
    and 'sync', which comes from the owner's setup) keep running.
  - Snapshots: no extra API calls. Whatever the crawler already fetches is saved as that day's snapshot when it
    arrives; the active snapshot job stays for home and watched alliances.
- Rejected: the suggested options for 2 and 4 (watched-only quiet lists; open status pages with a notice).

## 2026-11-15 · (Closed 2026-11-16, see above) Four product decisions from the UX review
Raised by the site-wide UX review (PR #33). Nothing is built for these yet; each becomes its own PR once decided.

1. **"You" block on home.** Let a signed-in player link a governor ID to their account so home leads with them
   (power, rank, weekly change, gift codes still to redeem). The site cannot verify an ID belongs to the person.
   - Options: show it as "your player" with no proof (easy); or verify ownership, e.g. a code in the in-game
     profile (hard, maybe impossible through MightPulse).
   - Suggested: link without verification, worded "Your player", never "verified".
2. **Quiet members on every roster.** "Who stopped growing" needs daily history, which is kept only for watched
   alliances and the home alliance. Watched alliances already link to /history/quiet (PR #33).
   - Options: keep it to watched alliances (no cost); or snapshot every alliance the crawler reads (more storage,
     more snapshot work).
   - Suggested: keep to watched alliances; tell people on alliance pages that watching turns it on.
3. **Weld (gold) does two jobs.** Weld means stale and milestone (Fixed State Rule), but it is also one of the seven
   alliance series colours (NAM renders weld), so an alliance can read as "stale".
   - Options: take weld out of the alliance series and add another neutral wool (some alliances change colour once);
     or accept the clash.
   - Suggested: take it out.
4. **Gift-code status pages are open.** /gift-codes/me?id=… shows any player's redeem status and auto-redeem
   registration to anyone with the ID, and IDs are public on every roster.
   - Options: keep open and say so on the page; or require sign-in and show it only to the account that registered
     the ID (friction, against "link first").
   - Suggested: keep open, add the notice, hide anything the owner considers personal.
