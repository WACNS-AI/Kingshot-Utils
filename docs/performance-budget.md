# Performance budget

What a phone downloads for each key page is held to numbers in `Kingshot-Utils.Tests/Budget/perf-budget.json`. The test is
`PerformanceBudgetTests`; it runs with the rest of the unit tests in CI. `BudgetTests` keeps the raw script and stylesheet
ceilings (see [css-budget.md](css-budget.md)); this budget is in bytes after gzip, which is what the network carries
(Cloudflare compresses in front of the site; the app itself does not).

## What is measured, per route

Routes: `/privacy`, `/signin`, `/`, `/intel`, and `/players/183828662` (a stored-data page built from the `player_full.json` fixture).

| Measure | What it counts |
|---|---|
| `htmlGzip` | the page's HTML, gzip (optimal), line endings normalised to LF |
| `cssGzip` | `app.min.css`, gzip |
| `jsGzip` | every script the page names plus what they import (the same walk `BudgetTests.ScriptFiles` does), gzip, each file on its own |
| `fontPreloadBytes` | raw size of the `.woff2` files the page preloads |

A measure fails when it is more than `slackPercent` (10%, at least `minSlackBytes`) over its recorded number. It also fails when
it is more than `ratchetPercent` (25%) under it: a saving has to be written down, so it cannot be spent again unnoticed.

## Reading a failure

The message names the route, the measure, the measured value, the limit and the file:

```
/intel: jsGzip is 21480 bytes; the budget is 18308 (+1830 slack = 20138). Cut what the page sends, or raise it deliberately in Budget/perf-budget.json with a reason in the pull request.
```

1. Find what grew (`git diff --stat` on `wwwroot/js`, `wwwroot/css/v2`, the layout and the page's views).
2. Cut it, or share it. Only if the weight is worth it, raise the number in the JSON and say why in the pull request.
3. When a change makes a page lighter by more than the ratchet, lower the number. Run the `Prints_the_current_numbers` fact
   to see the measured table in the same shape as the file:
   `dotnet test Kingshot-Utils.Tests --filter FullyQualifiedName~Prints_the_current_numbers --logger "console;verbosity=detailed"`.

Gzip output differs by a few bytes between zlib builds (a Windows machine and CI), which the slack covers. Numbers are recorded from
the test run, not from a browser.

## Low-data mode

With `Save-Data: on` (or the visitor's choice), the same pages must send no picture except the brand marks, no font preload,
and neither `aurora.js` nor `transitions.js`; `htmlGzip + jsGzip` must be at most `lowData.totalGzipRatioOfNormal` of normal.
That ratio is measured on the pages without photos, so it is mostly the two scripts; the larger saving (pictures and fonts)
is in the journey (`PerformanceBudgetJourney`, run in CI only), which sums response bodies by type in a normal and a low-data browser.

## Server time

Not in this file. `Speed/ceilings.json` holds each page's median time and query count (`SpeedTimeTests`); the admin traffic page
shows the real p50 and p95 per route from the request log.

## Baseline (2026-12-14)

| Route | HTML | CSS | JS | Font preload (raw) |
|---|---|---|---|---|
| `/privacy` | 12,251 | 26,273 | 16,080 | 75,024 |
| `/signin` | 4,924 | 26,273 | 12,595 | 75,024 |
| `/` | 5,783 | 26,273 | 16,080 | 75,024 |
| `/intel` | 5,976 | 26,273 | 18,308 | 75,024 |
| `/players/183828662` | 11,549 | 26,273 | 16,628 | 75,024 |

Arabic pages also preload `NotoSansArabic-Variable.woff2` (about 126 KB); the journey measures them.
