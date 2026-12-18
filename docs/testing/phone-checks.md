# Phone checks (stage 0 checklist on a phone's own browser)

`.github/workflows/phone-checks.yml` runs the owner's phone checklist (`docs/testing/stage0-checklist.md`) on GitHub
Actions, in a phone's own browser engine, in English and in Arabic:

- **Android**: an Android 14 emulator (API 34, Google APIs, x86_64, Pixel 6 profile) driving **Chrome**.
- **iOS**: an iPhone simulator (iOS 18 on the `macos-15` runner, the newest runtime if it has no 18) driving **Mobile Safari**.

The flows are [Maestro](https://maestro.dev) files in `tests/phone/flows`, one per checklist section. Nothing here runs
on a PC: browsers, emulators and simulators start only on CI runners.

## What runs where

1. **The site.** Each job builds `Kingshot-Utils.Journeys` and starts `PhoneChecks/PhoneChecksHost.cs` with
   `tests/phone/start-site.sh`. That is the same seeded site the browser journeys use (`SeededSite`: player ManOfSteel,
   alliance [NAM], kingdom 1241 drawn against 1305, gift code KINGDOM2026, the seeded visitor, the owner) on port 5080,
   against a throwaway MySQL 8.4 on the runner (Docker on Linux, Homebrew on macOS, `tests/phone/mysql-macos.sh`). The
   live and staging sites are never touched. The host is an xUnit fact that runs only when `PHONE_CHECKS_HOST` is set, so
   the journeys' own CI run lists it as skipped.
2. **The phone.** Both open the site as `http://localhost:5080`: the iOS simulator shares the runner's localhost, and the Android emulator's is forwarded to it (`adb reverse`). Not `10.0.2.2`: the site's sign-in cookies are `Secure`, which a browser keeps over plain http only from localhost.
   Before the checks, `tests/phone/android-ci.sh` turns off Chrome's first-run screens and its offer to translate the
   Arabic pages; `flows/common/chrome-screens.yaml` answers any that still show.
3. **The checks.** `tests/phone/run.sh` runs each named flow twice (`LANG=en`, then `LANG=ar`) and writes
   `results.tsv` (check, result, seconds, note). A failing check does not stop the others. Android starts Maestro once
   per check. iOS starts it once per language for all the job's flows and reads each flow's result from Maestro's JUnit
   report: every start builds and launches Maestro's XCTest driver on the simulator, a minute or two each time, and the
   extra screen-hierarchy reads after a failure cost about four minutes each, so iOS skips them (Maestro's own debug
   output keeps the hierarchy of the failing step).

### Why iOS is set up the way it is

The first iOS runs hit their 90-minute limit after six checks (9 to 18 minutes each). From their logs:

- **Driver starts.** Each `maestro test` and each `maestro hierarchy` started the XCTest driver again: 1 to 2.5 minutes for
  a check, about 4 minutes for each hierarchy read (two per failing check). Now one start per language.
- **Waiting for the screen to settle.** On the simulator `waitForAnimationToEnd` compares screenshots, and a screenshot
  of a page that is still loading took up to four minutes (Safari's first start on the fresh simulator). `go.yaml` no
  longer waits after opening a page on iOS (every check waits for the text it needs), and the workflow opens the site
  in Safari once before the checks.
- **Scrolling.** Safari gives Maestro only what is on screen or just past it. Maestro's own scroll read the screen many
  times per swipe: one swipe took 20 to 50 seconds, so a long page did not reach its end within minutes. On iOS
  `common/scroll-to.yaml` and `common/scroll-up.yaml` first move the page over half a screen at a time, slowly (no fling
  past the text), until the text is there, then scroll it on screen and to the middle.
- **Losing the driver.** Maestro sometimes loses its driver on the simulator ("Device became unreachable during
  swipeV2"); every later flow of that session then fails at once. `run.sh` runs those flows again in a new session (up
  to twice).
- **Column headings.** Safari reads text as drawn (`text-transform: uppercase` gives "WHAT"), Chrome as written; such a
  check matches in any case (`(?i)`).
- **A busy runner.** The simulator keeps the macOS runner so busy that the site answered slowly (thread pool
  starvation in its log) and Safari sometimes never finished a load. `go.yaml` waits on iOS until Safari's Stop button
  is gone and reloads a page still loading after a minute; the checks wait up to a minute for each page. On iOS 26 a tap or a page
  load took 30 to 100 seconds, so the workflow boots iOS 18 when the image has it. `common/hide-keyboard.yaml` taps
  Safari's Done key on iOS, where Maestro's `hideKeyboard` failed ("Couldn't hide the keyboard").
- **Maestro 2.14.0** (from 2.10.0): 2.13.0 fixed elements missing on iOS screens nested more than 60 levels deep.

### What the iOS simulator cannot read

**The alliance roster** (`/alliances/1241/NAM`, the seeded alliance's full roster of about a hundred members) reads as an
empty page on the iOS simulator: XCTest's snapshot of Safari returns the page with nothing in it (not even the tab bar),
every time, in English and Arabic, with Maestro 2.10.0 and 2.14.0, while shorter pages of the same site read fine. It is
not a site fault that a check could see (Chrome on Android reads the same page), so on iOS:

- **1.8** (`01-home`): the Alliance tab is tapped, but what it opens is not read; the check goes back to Home and on.
- **3.1** (`03-alliance`): not checked on iOS (real phone only there). **3.2** and **3.3** start on the Changes tab
  (`?tab=changes`), which has the same hero with the tag and the power.
- **Tab names.** Safari reads a tab of the bottom bar as one element, with what a screen reader says first ("1 new code
  Codes", "New Scout"); Chrome reads the label alone. `common/tab.yaml` taps the tab whose text ends with the label,
  inside the tab bar.
- **Resetting between checks.** Several checks run in one Maestro session on iOS, so each flow resets the site's
  settings itself (`onFlowStart`), not only `run.sh`.

## Starting a check in a known state

A browser can only open links, so the host adds GET helpers (test code only, nothing like them is in the app):

| Helper | What it does |
|---|---|
| `/__phone/start?as=guest\|user\|fresh&lang=en\|ar&to=/path` | Clears the site's cookies, sets the language cookie, signs in as nobody, the seeded visitor or a brand-new account (nothing linked or tracked), then opens `to`. |
| `/__phone/settings?Name=value` | Changes one site setting (for example `HomeKingdomId=` for "no home kingdom"). |
| `/__phone/setting?key=…&value=…` | Changes one catalog setting (for example `featureuse.enabled=false`). |
| `/__phone/reset` | Puts every setting back as seeded; every flow calls it when it starts (`onFlowStart`), and `run.sh` before each run. |

The owner checks sign in through the real owner sign-in page with the test site's own owner password (a test fixture).

### How the test site differs from the live one

Only where a phone on CI could not use it otherwise (all in `PhoneChecksHost.cs`, never in the app):

- **Plain http.** The sign-in cookies are sent without `Secure` (the live site is https; a browser keeps a `Secure`
  cookie over http from nowhere it trusts), and they are scoped to the whole site.
- **The owner's break-glass cookie is `SameSite=Lax`, not `Strict`.** Maestro opens each address as a link handed over by
  another app, which a browser counts as another site, so a `Strict` cookie would never come along.
- **A sign-in provider is switched on**, as on the live site, so signed-out pages offer sign-in (the Track button hides
  itself when no provider is on). A provider switches on only with a client id and secret, so it gets made-up ones; no
  provider is contacted.
- **The visitor limits** are raised to the most the settings allow, as for the browser journeys.

## The site's own words

Flows never spell the site's text. They name a resource key, for example `${output.t['Home.Title']}`, and
`tests/phone/make-strings.py` writes each key's English or Arabic text from `SharedResource.resx` and
`SharedResource.ar.resx` before the run. A key a flow names that the site does not have fails that step, before any
phone starts. `output.t` matches the text as part of a line, `output.e` the whole line (for short labels such as tab
names), `output.x` is the plain text.

## Reading a run

- The run's **summary** has one table: each check (`flow-language`) by platform, pass, fail or known site bug.
- `phone-results-*` artifacts hold each job's `results.tsv` (kept 3 days).
- A job with a failing check also uploads `phone-debug-*` (kept 3 days): Maestro's log and screenshots for each check,
  the screen hierarchy at the failure, the Android log, and the site's log. Set `PHONE_HIERARCHY` in the workflow to save
  the hierarchy at the end of every check on Android (useful when writing a new one); iOS keeps only the failing step's.

## Known site bugs

`tests/phone/known-bugs.tsv` lists checks that fail because the **site** is wrong (page, language, platform, what was
seen). Such a check shows as "known site bug" in red in the summary and does not fail the job; when it starts to pass, the
job warns that it should be taken off the list. A check is never loosened to make it pass.

## When it runs

- By hand: Actions, "phone checks", Run workflow.
- On a pull request that changes `Kingshot-Utils/Features`, `Views`, `wwwroot` or `Resources`, the host, the flows or the
  workflow.

It is not in the merge queue and not a required check: it reports, it does not block merges. A run takes about 20 to 30
minutes (Android, four jobs side by side). The iOS jobs run one at a time, five in all (sections 1 to 3; 4 alone; 5, 6
and 8; 7 alone; 9 to 13; about an hour each), each limited to 120 minutes; the seeded site serves for up to 130 minutes, so the job's
limit, not the site, ends a slow job. The public repository pays nothing for macOS minutes, but macOS runners are few: a
job that waits 15 minutes for one is cancelled ("The job was not acquired by Runner"). That is GitHub's capacity, not a
failing check: run the cancelled job again (`gh run rerun <run> --failed`).

## Adding a check

1. Add steps to the section's flow in `tests/phone/flows` (or a new `NN-name.yaml`), starting with
   `common/open.yaml` (`AS`, `TO`).
2. Use resource keys for every visible word; seeded values (ManOfSteel, NAM, 1241) may be spelled.
3. Add the flow to a group in the workflow's matrices, and map the checklist line to it in
   `docs/testing/stage0-checklist.md`.

## What a phone emulator cannot check

Some lines need a real phone (a push arriving, the system permission prompt and share sheet, a link preview inside a
chat app, pasting into a chat). The checklist marks them "real phone only". The flows also only prove that the right
text and states appear; whether the answer is right, clear and in the owner's words is still the owner's call.
