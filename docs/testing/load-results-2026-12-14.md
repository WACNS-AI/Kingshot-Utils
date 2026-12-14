# Load test results, 2026-12-14

Stage 1 exit check, load part. Run with `scripts/load/run-on-server.sh` on the Oracle server against the staging copy (no
outside calls), k6 limited to half a processor, ten signed-in test accounts, half the visitors reading Arabic. Each run
started in a quiet window (nothing in the merge queue, no deploy running) and lasted about 90 seconds at full load.
Marks: errors and refused answers at most 1%, stored pages p95 at most 800 ms, server processor average at most 80% and
90th percentile at most 95% (two tiers, owner ruling 2026-12-14), live site `/healthz` at most 1000 ms with none missed.

## Steps on the code at `main` after #374 and #381

| Visitors at once | Page views | Errors | Stored pages p95 | Processor avg / p90 (busiest sample) | Live `/healthz` slowest | Result |
|---|---|---|---|---|---|---|
| 150 | 5,667 | 0 | 47 ms | 48% / 74% (85%) | 12 ms | pass |
| 200 | 7,518 | 0 | 34 ms | 46% / 60% (68%) | 7 ms | pass |
| 250 | 9,421 | 0 | 49 ms | 51% / 71% (85%) | 13 ms | pass |
| 275 | 10,389 | 0 | 57 ms | 57% / 72% (90%) | 7 ms | pass |
| 300 | 11,238 | 0 | 105 ms | 61% / 85% (97%) | 9 ms | pass |
| 300 (repeat) | 11,219 | 0 | 90 ms | 62% / 84% (98%) | 7 ms | pass |

Every run: 100% of sign-ins, of pages in the visitor's language and of sign-in wall checks held; staging's memory stayed
under 25% of its limit and the server kept over 8.6 GB available.

## Earlier runs, for the record

- A 300-visitor run on older code (before #374 and #381) passed every visitor-facing mark but failed the processor peak
  (p90 99.6%, stored pages p95 522 ms). The current code is clearly lighter at that load.
- One 300-visitor run overlapped a deploy (#368) and is void: the deploy restarted both containers.

## What it means

- **300 people browsing at the same moment pass on this free 2-core server**, with the processor's 90th percentile at
  about 85% against a 95% mark. That is close to the edge: the ceiling is likely around 325 to 350 visitors at once.
- Memory is not a limit; the processor is. The next step up, if ever needed, is the Always Free allowance's other two
  cores (the account may use up to 4 cores and 24 GB at no cost).
- Re-run after changes that touch busy pages, and before inviting outside users.
