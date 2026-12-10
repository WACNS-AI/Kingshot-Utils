# Flaky tests

## How to read this

A flaky test fails on one run and passes on a re-run with the same code. Each one is listed here with its cause, so a red run is not a mystery twice.

- **Retried on CI** is the only table the CI workflow and the tests read. A unit shard whose failed tests are all named there is run once more, only those tests. If they pass, the shard passes and the job summary says so. A failure that is not named here still fails the run. Set the repository variable `TEST_RETRY_LISTED` to `false` to turn the retry off.
- **Fixed** is the history: what failed, why, and the pull request that fixed it. Nothing reads it.
- Rows in "Retried on CI" are one line each: the test's full name in backticks, the date first seen, what happened, the cause starting with `known`, `suspected` or `unknown`, and the status. At most 15 rows; fix or delete before adding more.
- A test that is intermittently red goes on this list in the same pull request that finds it, with its cause (see `docs/adding-a-feature.md`).

## Retried on CI

| Test | First seen | What happened | Cause | Status |
| --- | --- | --- | --- | --- |

## Fixed

| Test | First seen | What happened | Cause | Status |
| --- | --- | --- | --- | --- |
| `Kingshot_Utils.Tests.Features.SearchTests.Ids_exact_names_and_prefixes_rank_first_and_arabic_works` | 2026-12-10 | Failed once with hits `[22222222, 33333333]`: "Big Ali" missing | known: a data reset truncated `search_players` with full-text stopwords on, so the index lost pieces like "al"; the pooled test database kept it. Live site too, after an owner data reset | Fixed in P5 (DataReset and TestDatabases) |
| Tests that called the real MightPulse API | 2026-12-08 | Several classes failed without a code cause | known: a test site reached the real API and key tester | Fixed in #328 |
| Number-style tests | 2026-12-09 | Failures in other classes | known: one test's Arabic number style leaked into others | Fixed in #330 |
| The four classes of 2026-12-08 and 09 | 2026-12-08 | Names not recorded | to be filled from the run logs | Two causes fixed above |
