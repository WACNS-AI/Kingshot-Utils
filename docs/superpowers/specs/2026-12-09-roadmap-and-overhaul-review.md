# Roadmap and overhaul review (2026-12-09)

A review of `2026-12-06-one-year-roadmap.md` and `2026-12-06-feature-overhaul-plan.md` three days into the
build. It is a proposal only: nothing here is built, and the two documents are unchanged until the owner
decides. Section 7 lists the decisions.

> **Answered 2026-12-09:** the owner accepted every suggested answer in section 7. The answers are logged in
> `decisions.md`, and the roadmap, the overhaul plan, the Q1 index and `PRODUCT.md` were edited to match.

Facts in section 1 were checked against `origin/main` on 2026-12-09 (merged pull requests, migration files and
code). Where something could not be checked, it says so.

---

## 1. Where the build stands

The Q1 plan was written for December to February. Three days in:

| | Planned | On main | Left |
|---|---|---|---|
| Essential items | 58 | 44 | 14 |
| Can-slip items | 30 | 8 | 22 |

The 14 essential items still to build are the pages people will see:

| Ready to build now | Waits for |
|---|---|
| S9-a Home frame and My player | |
| S4-d Player profile | |
| S4-f Kingdom page and list | |
| S4-h My targets | |
| S7-a Schedule page | |
| S6-4 Web push | |
| S5-b2 KvK war room | |
| S8-e Privacy catalog and receipts | |
| | S9-b Briefing cards (S9-a) |
| | S7-b Header strip (S7-a) |
| | S4-e Alliance tabs and roster tool (S4-d) |
| | S4-k Target alerts (S4-h) |
| | S9-c Home KvK now (S9-b, S7-b) |
| | S9-d Home alerts and last visit (S9-a, S4-h, S4-k) |

So the foundations are in (Me, settings, insights, schedule model, quota planner, notifier, search), and the
visible payoff is not: Home, the player and alliance pages, the schedule page and push.

Loose ends the fast build left:

- **Preview has no verdict lines.** S1-8 merged with `VerdictLines` empty; wiring the insight engine was put off.
  The preview is what a signed-out visitor sees from a shared link, so today it shows the least interesting version.
- **Privacy catalog is behind the data.** S8-e is not built, but new stores shipped (verification checks, gift
  receipts, sign-up data, notification rows). They are classified only for the data reset.
- **The index is stale.** It says 76 pull requests in places and lists 88. Every planned migration number is off:
  unplanned work took 0052 to 0054, the merge order differed, and 0073, 0077, 0078 and 0080 to 0083 are unused gaps.
- **S3-a differs from its spec.** It arrived through another branch, with a "Me sheet" in place of the account menu
  the index describes.
- **`PRODUCT.md` is out of date.** It says everything works without signing in. The live site requires sign-in,
  by the owner's decision of 2026-12-06.
- Not checked: which merged features are switched on in the live site's admin, and whether each was looked at on
  a phone in both languages.

---

## 2. What changed since the plan was written

**Building is no longer the slow part.** The plan sized items in days and weeks and spread them over quarters. In
practice 52 items merged in three days. What limits progress now is different:

1. **The owner's attention.** Decisions, looking at each feature on a phone in English and Arabic, and data entry
   for game tables.
2. **The API quota.** Every new pull costs requests. Building a feature is cheap; running it is not.
3. **Evidence.** Nobody outside has used most of what merged this week. Usage analytics (K4) is planned for Q2, and
   the roadmap's own targets (section 6 there) cannot be measured before it.
4. **Upkeep.** Each feature adds settings, Arabic texts, admin screens and tests. The unit suite already starts
   about 2,800 test sites a run.

A calendar of quarters does not steer any of these. The proposal below replaces it with stages that end on
evidence from the live site.

---

## 3. Proposed change: stages with exit checks, not quarters

Keep the idea bank and the IDs. Replace section 5 of the roadmap ("Quarter by quarter") with stages. A stage ends
when its exit check is met on the live site, however long that takes.

| Stage | Name | What is built | Exit check (on the live site) |
|---|---|---|---|
| 0 | Finish what is visible | The 14 essential items of section 1, the preview's verdict lines, and "copy for chat" (S6-8, promoted) | The owner opens Home, a player, an alliance, the schedule and a shared-link preview on a phone, in both languages, and each leads with an answer. A new gift code reaches a phone by push |
| 1 | Prove it | Almost nothing new. Usage counts, a feedback button, fixes for what real alliances hit, and the platform work of section 5 | Three alliances besides the owner's have used it for two weeks. There is a baseline for every number in the roadmap's section 6 |
| 2 | Run the alliance | Workspace (D11, K6), lineup builder and phone editor (D4 to D6), one attendance store (D7), Bear Hunt linked (D8), announcements (D12) | An officer runs one event from sign-up to results without leaving the site (the roadmap's Q2 exit check, unchanged) |
| 3 | War desk | Prep contribution (B3), Prep Coach (B4), season history (B5), outposts (B8), who-to-hit refresh (B10) | Every KvK prep day has a coach page, and the quota planner shows the season fits the daily allowance |
| 4 | Personal growth and reach | Loadout (E1, E2), calculators, Advisor rework (E13), bots, recaps, more languages | Decided at the end of stage 1 from the usage counts |

Order inside stage 0, by dependency and by what unblocks the most:

1. S8-e Privacy catalog (it is a promise already made, and four stores are waiting on it).
2. S9-a Home frame, then S9-b Briefing cards.
3. S4-d Player profile, then S4-e Alliance tabs.
4. S7-a Schedule page, then S7-b Header strip.
5. S4-h My targets, then S4-k Target alerts.
6. S6-4 Web push.
7. S9-c, S9-d, S4-f, S5-b2.

**What "done" means, from now on.** Merged is not done. An item is done when it is:

- on the live site and switched on;
- accepted by the owner on a phone in English and Arabic;
- counted (its page or action shows in the usage counts);
- listed in the privacy catalog if it stores anything about a person;
- configurable in admin, per the house rule.

The index gets one more column for this ("live and accepted"), and the Q1 index is corrected to match main
(88 rows, the real migration numbers, S3-a as built).

---

## 4. Proposed changes to the idea bank

### Move earlier

| ID | Idea | Why earlier |
|---|---|---|
| K4 (a small first part) | Usage counts per feature, per week, by language and role, with no personal data | Without it, stage 1 has nothing to decide with. The request log and `PageCatalog` already hold what it needs |
| G7 / S6-8 | Copy for chat, formatted for WhatsApp and Telegram | Officers share links in chat (`PRODUCT.md`). This and the preview are how new people arrive |
| S1-8 follow-up | Verdict lines in the preview | A shared link should show the best line, not an empty frame |
| H1, B16 | Recaps and KvK share cards as images | They use stored data only, so they cost no quota, and they are what people forward |
| I6, J8 | Low-data mode and a performance budget | The audience is on phones, often cheap ones, between game sessions |
| K8 | Restore drill | Twice a year is too rare for a single server. A monthly automatic restore into a scratch database, using the existing `restore-drill.sh`, costs nothing once set up |

### Rank by quota, not by size

The scarce thing is requests to MightPulse. For every idea that pulls new data, the quota planner already
projects the daily calls. Add one figure beside it: **weekly users per 1,000 calls**, from the usage counts. Then:

- Ideas built on snapshots the site already keeps cost nothing to run: change feeds (A3, A4), verdicts,
  projections (A7), transfers detected from snapshots (A12), recaps (H1), season history once stored (B5).
  Prefer these.
- Ideas that need steady new pulls are expensive: live prep leaderboards (B2, B3), hourly snapshots (J3), full
  rosters (`members_full`), global lists (A18), kingdom ratings for 2,000 kingdoms (B6). Each should name its
  daily cost before it is built, not at switch-on.

### Push out or drop

| ID | Idea | Why |
|---|---|---|
| G8 | Public API foundation, built but disabled | Code nobody can use still needs upkeep. Build it when someone asks and MightPulse's terms allow it |
| G4 before G5 | Discord bot before Telegram | The audience avoids Discord. Ask the stage-1 alliances which chat app they use, and build that bot first |
| D16 | Recruitment board | It brings moderation work (K7) for one maintainer |
| E14 | Simulators | Already hedged in the roadmap; no credible formula source exists |
| B6, A18 | Kingdom ratings, global lists | Wide data means wide pulls. Revisit when the quota allows |
| D22, L2 | Multi-alliance, alliance tier | Wait until workspaces have users |

### New ideas

| ID | Idea | What it is |
|---|---|---|
| N1 | Switch-on ledger | One admin page: every feature key, whether it is on, who can see it, when the owner last accepted it in each language. The "live and accepted" column comes from here |
| N2 | "Was this useful?" on verdict lines | One tap. It tunes the insight thresholds with real answers and shows which verdicts people read |
| N3 | "What should we build next?" page | Signed-in users vote on a short list the owner picks from the idea bank. It replaces guessing among 150 ideas |
| N4 | Alliance invite kit | An officer gets one link and a QR code for their alliance. Members who open it are linked to the alliance in one step, and the officer sees who joined. This is how "alliances with a workspace" grows |
| N5 | One daily briefing push | By default a member gets one push at reset time with the day's items, instead of one per event. Fewer people switch push off. Per-event pushes stay as an option |
| N6 | Data source status line | When MightPulse is down or the quota is spent, every page says so and shows the saved copy with its date. Builds on DC-4 |
| N7 | "Help fill the tables" page | The same idea as "Help localize" (I2), for game-data tables: players submit values with a source, the owner reviews. Game data entry is the owner's time, and calculators cannot ship without it |
| N8 | Written terms with MightPulse | Before public recaps (H1), SEO pages (H2) or any API (G8): what may be republished, and how it must be credited. A decision and an email, not code |

---

## 5. Platform work the roadmap does not have

Found while working on the build pipeline this week, and from reading the Oracle account on 2026-12-09. P0 is
urgent; the rest is not urgent today, but all of it gets harder later.

### What the Oracle account shows (read on 2026-12-09)

| What | Found |
|---|---|
| Account | Personal, plan "free tier", in the free trial (state "promo") since 2026-11-14. Never upgraded |
| Server | One instance, `kingshot`: A1.Flex, 2 processors, 12 GB, Ubuntu 24.04, running, in Riyadh |
| Load | Processor: daily average 1.4 to 3.5%; 95th percentile 2.6 to 13.6% per day (2 to 8 December). Memory: daily peak 15 to 18% since 30 November |
| Disk | One 100 GB boot disk, 28% used. 100 of the 200 GB free block storage left |
| Disk backups | None. No backup policy on the boot disk |
| Database backups | Nightly dump to Cloudflare R2 at 03:30 UTC, newest 14 kept; last one 2026-12-09, succeeded |
| Alarms and budgets | None |
| Network | Only SSH (port 22) is open, to any address. The site itself comes in through the Cloudflare tunnel |
| Cost so far | 0 in November and December |

| # | Item | Why |
|---|---|---|
| P0 | **Keep the server from being reclaimed when the free trial ends.** | The trial started 2026-11-14 and Oracle's trial lasts 30 days, so it ends around 14 December (the billing page in the console shows the exact date). After that the account is "Always Free", and Oracle's published policy reclaims an Always Free instance that is idle for 7 days: processor 95th percentile under 20%, network under 20%, and for A1 servers memory under 20% (worth confirming on their site). The server is under all three today. Upgrading the account to Pay As You Go removes the idle rule and keeps Always Free resources free; with a budget alert at 1 dollar, any charge is seen the same day. Keeping the server busy on purpose to beat the check is not a fix. The owner has to do this in the console |
| P1 | **MySQL 8.0 to 8.4.** | The server and the tests run `mysql:8.0`. By Oracle's published schedule 8.0 stopped receiving fixes in April 2026 (worth confirming on their site). 8.4 is the long-term release. Do it in stage 1, after a restore drill and a boot-disk backup taken just before (the free allowance includes 5 disk backups; none exist today). **Status: live on 8.4 since 2026-12-14** (8.4.13; plan `docs/superpowers/plans/2026-12-14-stage1-mysql84.md`) |
| P2 | **A staging copy of the site.** | A merge is live in about 50 seconds, and items now merge by the dozen. The server's memory peaks at 18% and its processor averages 3%, so a second site on the same server, running the `kingshot_test` data, fits easily and gives the owner a place to accept features before they are switched on live. A second server also fits the free allowance (2 processors, 12 GB and 100 GB of disk are left), but it adds upkeep; keep it for when the first way gets in the way |
| P3 | **Deploy secrets in a protected environment.** | Today any workflow on any branch of the repository can read the deploy key. A GitHub "production" environment limits it to `main`. The owner has to move the secrets; the workflow change is one line |
| P4 | **Tests share a site where they can.** | Every test starts its own copy of the site: about 320 ms each on CI, about 2,800 times a run, and the suite grows with every feature. A scan on 2026-12-09 found only 9 of 424 test classes (about 1% of the suite's time) that could share one as they are: the rest sign in, write data or configure their site. So this is not a quick conversion. It is a rule for new tests (a class shares one site, and each test makes data under its own ids) and a rewrite of the heaviest classes one at a time, each proven by repeated runs. It remains the largest saving left in test time |
| P5 | **Flaky test list.** | Tests in four classes failed without a code cause on 2026-12-08 and 09, each costing a full run. Two causes were found: tests were calling the real MightPulse API (pull request #328), and one test's Arabic number style leaked into others (#330). A full-text search test that failed once is unexplained. Keep a short list in the repository of tests that failed and passed on re-run, with the cause when known |
| P6 | **Branch clean-up.** | The repository has 314 branches, nearly all merged. Turn on "delete branch on merge" and delete the merged ones |
| P7 | **Migration numbers given at merge, not in the plan.** | The plan numbered migrations in advance, and unplanned work shifted all of them. A small check at merge time that takes the next free number avoids renumbering and the gaps. Ruling (P7): gaps are allowed; the check warns on them and never fails |
| P8 | **Cost of the data source.** | The Mighty tier is the site's only real running cost, and several planned features depend on it. Put the monthly figure in admin beside the quota, so the supporter tier (L1) has a number to cover |
| P9 | **Alarms on the server.** | Nothing tells the owner when the server stops, the disk fills or the nightly backup fails; today it is found by opening the site. Oracle's monitoring and notifications have free allowances: an alarm for "server not reporting", disk over 80% and processor over 90% for an hour, sent by email |
| P10 | **SSH open to any address.** | The deploy job connects from GitHub's runners, whose addresses change, so port 22 is open to all. Sign-in is by key only, so this is not urgent. Later, the deploy could connect through the Cloudflare tunnel instead and port 22 could be closed |

### P2 in detail: the staging site

**What it is for.** A merge is live in about 50 seconds, and a feature reaches people as soon as its key is switched
on. The staging site is where the owner switches a feature on first, checks it on a phone in both languages, and only
then switches it on live. It is the place where the "accepted" part of "done" (section 3) happens.

**Checked on the server on 2026-12-09:**

| What | Found |
|---|---|
| Databases | `kingshot` (live, 128 MB, 94 tables) and `kingshot_test` (38 MB, 59 tables) in the same MySQL |
| `kingshot_test` | Used by app runs on the PC through an SSH tunnel. Those runs apply migrations that are not merged yet, which is why it has 35 fewer tables than live and its own shape |
| MySQL users | `kingshot` can touch only `kingshot`; `kingshot_test` can touch only `kingshot_test` |
| Room | The live app uses about 170 MB of memory and under 1% of the processor. The server uses 1.9 of 12 GB |
| Tunnel | One Cloudflare tunnel, managed from the Cloudflare dashboard by token, sends the site's address to the app |

**The design:**

1. **Its own database, `kingshot_staging`, not `kingshot_test`.** The PC runs put unmerged migrations into
   `kingshot_test`; a staging site running main would then meet tables main does not know. Staging gets a third
   database and a third MySQL user that can touch only it.
2. **One more container, `app-staging`,** in the same `compose.yml`: the same image as live, a 1 GB memory limit,
   the staging database, and its own master key.
3. **It runs what live runs.** The deploy job updates `app-staging` right after live, with the same image. Features
   are tried on staging by switching their key on there first. Later, a button in Actions can put a chosen pull
   request's tested image on staging, to look at something before it merges.
4. **Its own address, behind a sign-in wall.** `test.kingshot.wacns.com` (any name the owner prefers) is added to the
   existing tunnel in the Cloudflare dashboard, pointing at `app-staging`. Cloudflare Access (free up to 50 people)
   lets only the owner's email in. No port is opened on the server. Both are dashboard steps for the owner.
5. **It cannot reach the outside world as the live site.** This is the part that has to be right:
   - its own master key, so the MightPulse keys copied from live cannot be read, and no call spends the live quota;
   - pushes, emails and any other message to real people switched off by a staging setting that the app checks
     before sending, whatever the admin settings in the copied data say;
   - crawlers and scheduled jobs off by the same setting;
   - a "STAGING" strip on every page, so a screenshot is never mistaken for the live site.
   Any other secret the app keeps (push keys, mail keys) is checked the same way while this is built.
6. **Data: a copy of live, refreshed weekly from the nightly backup.** `restore-drill.sh` already loads the newest
   backup into a scratch database and checks it. A weekly version loads it into `kingshot_staging` instead and keeps
   it. That makes the weekly refresh the restore drill too (K8), for free. The copy holds what live holds (players,
   alliances, the owner's account), and only the owner can open it.

**Cost:** about 200 MB more memory, a second database of about 130 MB, and next to no processor. Nothing to pay.
It does not lift the server over Oracle's idle line (P0); only the account upgrade does that.

**Order of work, one pull request each:** (a) the staging setting that switches off everything outward, with tests;
(b) the third database and user, and `app-staging` in `compose.yml` and `setup.sh`; (c) the deploy job updates it;
(d) the weekly refresh from the backup. The owner adds the address and the Access rule in Cloudflare between (b) and
(c).

---

## 6. Changes to the overhaul plan

The overhaul plan's diagnosis and structure hold. Three corrections:

1. **Section 7 (delivery batches) is overtaken.** Batches A and B are merged, and parts of C, D, E, F and G. Replace it with a
   pointer to the corrected index and to stage 0 above.
2. **Section 4.1 (Home) should be built first among what is left**, not last. The plan put it last because it needs
   its parts; the parts now exist (Me, schedule model, insights, notifier, gift codes page). Home is the page that
   shows the whole idea in one screen.
3. **Section 3, F7 (access).** State plainly that the sign-in wall stays and the preview is the public face, and
   update `PRODUCT.md` to match. Then treat the preview as a product surface with its own acceptance check: a
   player link, an alliance link and a KvK link, opened signed-out on a phone.

---

## 7. Decisions for the owner

| # | Question | Suggested |
|---|---|---|
| 1 | **Before about 14 December:** upgrade the Oracle account to Pay As You Go, with a budget alert at 1 dollar (P0)? | Yes, this week. It is the only question with a deadline: once the trial ends, an idle server can be reclaimed. Always Free resources stay free after the upgrade |
| 2 | Replace the quarter plan with the stages of section 3? | Yes |
| 3 | Hold every stage 2 to 4 item until stage 0 is accepted and stage 1 has run two weeks? | Yes. Platform work (section 5) and fixes continue |
| 4 | Adopt the "done" definition of section 3 (live, accepted in both languages, counted, in the privacy catalog)? | Yes |
| 5 | Which three alliances try it in stage 1? | The owner's choice; one that reads Arabic, one that reads English |
| 6 | A staging site as designed in "P2 in detail" (its own database, cut off from MightPulse and from messaging real people, behind Cloudflare Access, refreshed weekly from the backup)? | Yes, in stage 1. It fits on the same server (about 200 MB more memory). The owner adds the address and the Access rule in the Cloudflare dashboard |
| 7 | MySQL 8.4 in stage 1 (P1)? | Yes, after a restore drill on a copy and a boot-disk backup taken just before |
| 8 | Telegram bot before Discord bot? | Ask the stage-1 alliances; build the one they use |
| 9 | Put the public API foundation (G8) on hold? | Yes, until someone asks and the terms are clear |
| 10 | Ask MightPulse for written terms before any public recap or SEO page (N8)? | Yes, now; it takes time to get an answer |
| 11 | Move the deploy secrets to a protected environment (P3), and add server alarms (P9)? | Yes to both. The secrets take ten minutes in GitHub settings; the alarms are free and Claude can set them up once the owner agrees |

Once these are answered, the roadmap's section 5, the overhaul plan's section 7 and the Q1 index are edited to
match, and each answer is logged in `decisions.md`.
