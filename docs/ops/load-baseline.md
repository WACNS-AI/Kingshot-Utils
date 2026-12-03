# Load test and baseline

This page explains the load script in `scripts/load/`, how to run it, and the baseline numbers it produces. The script needs nothing installed beyond the .NET SDK.

> **Warning:** pointing the script at the live site (`kingshot.wacns.com`) sends real traffic to the live site. Use a test address. The script refuses the live site unless you add `--allow-live`.

## What it does

It sends ordinary page requests (GET) to the public pages listed in `scripts/load/paths.txt`, several at a time, for a set number of seconds. It does not sign in. For each page, and for all pages together, it reports:

| Column | What it means |
|---|---|
| Requests | How many requests were sent and got an answer, or failed. |
| Errors | Requests that came back as a server error (5xx), or got no answer at all (timeout, refused connection). |
| Req/s | Requests per second over the run. Higher is more load handled. |
| p50 ms | The typical wait: half the requests were this fast or faster. |
| p95 ms | The slow end: 95 out of 100 requests were this fast or faster. |
| Max ms | The slowest single request. |
| 2xx, 3xx, 4xx, 5xx, No answer | How many replies fell into each group. 2xx is a normal page. 3xx is a redirect, for example to sign-in; the script does not follow it, so it counts as 3xx. 4xx is "not found" or similar. |

Times are in milliseconds and include reading the whole page. The script stops starting new requests when the time is up and waits for the ones already sent, so a run can go over the time you set by up to about 30 seconds when a page hangs.

Pages behind sign-in show up as 3xx, or as a normal 2xx page that is the sign-in form. To test them as a signed-in user, pass a cookie with `--cookie name=value`. The cookie is sent with each request and is never printed or written to a file.

## The command

From the repository root:

```
dotnet run scripts/load/load.cs -- --base http://localhost:5199 --seconds 30 --concurrency 10
```

| Option | Meaning | Default |
|---|---|---|
| `--base <url>` | The site to test. Required. | none |
| `--paths <file>` | The page list, one path per line. | `scripts/load/paths.txt` |
| `--concurrency <n>` | How many requests are in flight at once (1 to 500). | 10 |
| `--seconds <n>` | How long to keep sending (1 to 3600). | 30 |
| `--cookie <name=value>` | A sign-in cookie for pages behind sign-in. Never printed. | none |
| `--allow-live` | Needed to run against the live site. Do not use this for a baseline. | off |
| `--self-test` | Checks the percentile calculation and exits. | off |

At the end the script prints a plain-text summary and a Markdown table. Paste the **All pages** row into the baseline table below.

## How to start the app on test data

The app must run against the test database, not the live one.

1. Open your tunnel to the test database on port 3307.
2. Run the app with your test-database script:

```
. $HOME/.kingshot-oracle/use-test-db.ps1
dotnet run --project Kingshot-Utils --no-launch-profile --urls http://localhost:5199
```

3. In a second terminal, run the load command above with `--base http://localhost:5199`.

## Baseline

The numbers below come from the app running locally on test data (the `kingshot_test` database, through the owner's tunnel). They do not come from the live site. Add a row each time you run the test, so changes over time can be seen.

| Date | App commit | Seconds | Concurrency | Requests | Errors | Req/s | p50 ms | p95 ms | Max ms | Notes |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| 2026-12-04 | | | | | | | | | | Not run yet: the tunnel was closed when this page was written. |
