# Auto-redeem: parallel calls, healthy proxies first, honest estimate — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make gift-code auto-redeem use many exits at once, prefer healthy proxies, and show a realistic run-time estimate.

**Architecture:** `RedeemPacer` books slots under a lock and waits outside it. `RedeemExits` hands an exit to one caller at a time, ranks ready exits by consecutive problems, doubles a failing exit's rest up to a cap, and measures call durations. `GiftCodeRedeemJob.RunBatchAsync` runs N `ProcessAsync` calls at once. A pure `RedeemEstimate` computes calls per minute for the admin page.

**Tech Stack:** ASP.NET Core MVC .NET 10, MySQL via Dapper, xUnit, `Microsoft.Extensions.Time.Testing.FakeTimeProvider`.

**Spec:** this plan's Context section, owner-approved in chat (no separate spec file).

## Context (the spec)

Problem (verified in code): auto-redeem is slow and most of the owner's 598 proxies sit idle while 262 redemptions wait.
- `GiftCodeRedeemJob.RunBatchAsync` (`Kingshot-Utils/GiftCodes/Redeem/GiftCodeRedeemJobs.cs`) handles due rows one at a time. Each call waits through a proxy; dead free proxies cost up to 15 s (ConnectTimeout) or 30 s (`GiftCodeRedeemer.Timeout`).
- `RedeemPacer.WaitTurnAsync` holds one global `SemaphoreSlim` while it `Task.Delay`s, so exits queue behind each other.
- `RedeemExits.NextAsync` is plain round robin: a proxy that just failed is picked again as soon as its cool-down ends, before proxies never tried.
- The admin "Estimated run time" (`Views/AdminGiftRedeem/Index.cshtml` line 25, `PendingWork / CallsPerMinute`) assumes all exits work in parallel.

Decided design:
1. Parallel calls: `SiteSettings.GiftRedeemParallelCalls` (default 16, clamp 1-64), editable in the Auto-redeem settings form with en + real Arabic label/help. `RunBatchAsync` runs up to that many `ProcessAsync` at once; never two rows for one governor ID at once (a row whose governor is in flight is deferred later in the batch). Stop conditions keep today's meaning: after `NeedsManual`, or after a RateLimited/Failed/null outcome when the queue is now paused, start no NEW rows; in-flight ones finish (not cancelled). Returns the count handled.
2. Pacer: book the exit's next slot under the lock, wait OUTSIDE it; same exit still spaced 60/perMinute s; interface unchanged.
3. Exits: (a) an exit in use by an in-flight call is not handed out again until `Release(RedeemExit)`; the direct connection follows the same rule. (b) Consecutive problems per exit (reset on any answer that is not RateLimited/ExitProblem); `NextAsync` prefers ready exits with fewer consecutive problems, round robin among equals. (c) A failing exit's rest doubles with each consecutive problem (base = owner's retry delay), capped by `SiteSettings.GiftRedeemProxyMaxRestMinutes` (default 60, clamp 1-1440), same form. Exits are NEVER removed or disabled automatically. (d) Record call duration and keep a moving average for the estimate.
4. Honest estimate: calls/min = min(ready exits x perMinute, parallel calls x 60 / average call seconds (5 s until measured)); computed in testable C#, not the view; existing resource strings kept; add hint "at about N calls a minute".
5. Settings follow the existing SiteSettings pattern (init defaults cover legacy stored rows; controller validation; admin form; tests). Nothing hard-coded beyond clamps.

## Global Constraints

- Namespace `Kingshot_Utils.GiftCodes.Redeem`; source under `Kingshot-Utils/`, tests under `Kingshot-Utils.Tests/`.
- Run tests only as `dotnet test --artifacts-path .testbuild -- xUnit.MaxParallelThreads=2` (add `--filter "FullyQualifiedName~X"` for task runs). The full suite runs once at the very end.
- Never auto-pause or auto-remove an exit; removal stays the owner's button.
- Every user-visible string has an English and a real Arabic resource (`Resources/SharedResource.resx`, `SharedResource.ar.resx`).
- Commit messages end with the two trailer lines `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>` and `Claude-Session: https://claude.ai/code/session_01PBL5XRVz7pxBUo6K34UqBB`.

## Review Focus

- One exit only (direct, no proxies) with 16 parallel workers: callers must wait for the release, NOT see "no exit" and pause the run.
- All exits cooling: `NextAsync` returns null at once (pause path unchanged), never waits.
- Cancellation while waiting for the pacer or for a free exit must release the exit it took.
- Two due rows for the same governor (two codes): never in flight together; both still handled in the batch.
- A row that returns early (queue paused after exit acquired) must still `Release`.
- Rest doubling must not overflow with large consecutive counts, and the cap wins over the base.

Tasks 1-5 are sequential. Task 3's Interfaces are consumed by tasks 4 and 5.

---

### Task 1: The two settings

**Files:**
- Modify: `Kingshot-Utils/Settings/SiteSettings.cs` (after `GiftRedeemPerMinute`, ~line 323)
- Create: `Kingshot-Utils/GiftCodes/Redeem/RedeemLimits.cs`
- Modify: `Kingshot-Utils/Controllers/AdminGiftRedeemController.cs` (form class, `From`, validation ~line 284, save ~line 362)
- Modify: `Kingshot-Utils/Views/AdminGiftRedeem/Index.cshtml` (settings grid beside `gr-rate` / `gr-delay`, ~line 615-625)
- Modify: `Kingshot-Utils/Resources/SharedResource.resx`, `SharedResource.ar.resx`
- Test: `Kingshot-Utils.Tests/GiftCodes/RedeemPagesTests.cs`

**Interfaces:**
- Produces: `int SiteSettings.GiftRedeemParallelCalls` (default 16), `int SiteSettings.GiftRedeemProxyMaxRestMinutes` (default 60); `static class RedeemLimits` with `const int ParallelMin = 1, ParallelMax = 64, MaxRestMin = 1, MaxRestMax = 1440`, `static int Parallel(SiteSettings s)` and `static TimeSpan MaxRest(SiteSettings s)` (both clamp the stored value).

- [ ] **Step 1: Write the failing tests** in `RedeemPagesTests.cs`:
```csharp
// in the defaults block of Settings_save_with_defaults_and_store_the_secret_encrypted
Assert.Equal((16, 60), (defaults.GiftRedeemParallelCalls, defaults.GiftRedeemProxyMaxRestMinutes));
// Form(...) gains ["parallelCalls"] = "8", ["proxyMaxRestMinutes"] = "30"; after the ok save:
Assert.Equal((8, 30), (s.GiftRedeemParallelCalls, s.GiftRedeemProxyMaxRestMinutes));
```
New `[Fact] Parallel_calls_and_max_rest_are_validated_and_forms_without_them_keep_stored_values`:
post `parallelCalls=0` and `65` -> 400, body contains `ParallelCalls`; `proxyMaxRestMinutes=0` and `1441` -> 400, body contains `MaxRest`; a form lacking both fields (after `Configure` set 20 / 90) -> redirect `?done=saved` and the stored values are unchanged.
Also `Assert.Equal(1, RedeemLimits.Parallel(new SiteSettings{GiftRedeemParallelCalls=0}))`, `64` for 1000; `MaxRest` gives `TimeSpan.FromMinutes(1)` for 0 and `TimeSpan.FromMinutes(1440)` for 99999.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~RedeemPagesTests"`; expect compile FAIL.
- [ ] **Step 3:** Add the two `init` properties with `<summary>` docs; add `RedeemLimits`; add form fields `int? ParallelCalls`, `int? ProxyMaxRestMinutes` (+ `From`); validate like the proxy-check fields (`form.X ?? current.X`, error codes `"ParallelCalls"`, `"MaxRest"`); save both; add two number inputs (ids `gr-parallel`, `gr-maxrest`, names `parallelCalls`, `proxyMaxRestMinutes`, min/max from `RedeemLimits`, `Bad(...)` classes). Resources: `Admin.GiftRedeem.Set.ParallelCalls`, `Admin.GiftRedeem.Set.ParallelCallsHelp`, `Admin.GiftRedeem.Set.MaxRest`, `Admin.GiftRedeem.Set.MaxRestHelp`, `Admin.GiftRedeem.Error.ParallelCalls` ("Parallel calls: 1 to 64."), `Admin.GiftRedeem.Error.MaxRest` ("Longest rest for a failing connection: 1 to 1440 minutes."). Help says in plain words: calls in flight at once; a failing connection rests the retry delay, doubling on each failure, up to this. Arabic written properly, matching neighbouring Arabic wording; help rendered the way neighbouring fields render theirs.
- [ ] **Step 4:** Run the same filter and `--filter "FullyQualifiedName~Localization"`; expect PASS.
- [ ] **Step 5:** Commit `Auto-redeem: parallel-calls and max-rest settings`.

---

### Task 2: Pacer books under the lock, waits outside

**Files:**
- Modify: `Kingshot-Utils/GiftCodes/Redeem/RedeemPacer.cs`
- Test: `Kingshot-Utils.Tests/GiftCodes/RedeemPacerTests.cs` (create)

**Interfaces:** `IRedeemPacer.WaitTurnAsync(string exitKey, int perMinute, CancellationToken ct)` unchanged.

- [ ] **Step 1: Failing tests** (`FakeTimeProvider` at `RedeemEnv.T0`, `new RedeemPacer(clock)`; perMinute = 30, spacing 2 s):
  - `Different_exits_do_not_wait_for_each_other`: `a` first call completes at once; second `a` call not completed; a call on `b` completes without advancing the clock while the second `a` is still pending.
  - `Same_exit_is_spaced_by_60_over_per_minute`: second call on `a` not complete; `Advance(1.9 s)` still not; `Advance(0.1 s)` complete.
  - `Three_callers_on_one_exit_get_consecutive_slots`: three on `a`; first is immediate; after `Advance(2 s)` exactly two complete; after another `Advance(2 s)` all three.
  - `Cancelling_a_waiter_does_not_block_others`: a cancelled waiter's task is Canceled; a call on another exit still completes.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~RedeemPacerTests"`; the first test FAILs against the old code.
- [ ] **Step 3:** Rewrite `WaitTurnAsync`: under a plain `lock`, `slot = max(now, _next[key])`, set `_next[key] = slot + spacing`, `wait = slot - now`; leave the lock, then `Task.Delay(wait, time, ct)` if `wait > 0`. Remove the `SemaphoreSlim`. A cancelled waiter keeps its booked slot (comment it).
- [ ] **Step 4:** Run the filter, expect PASS; then `--filter "FullyQualifiedName~Redeem"`.
- [ ] **Step 5:** Commit `Auto-redeem: pacer waits outside its lock`.

---

### Task 3: Exits — busy tracking, healthy first, doubling rest, durations

**Files:**
- Modify: `Kingshot-Utils/GiftCodes/Redeem/RedeemExits.cs`
- Modify: `Kingshot-Utils/GiftCodes/Redeem/GiftRedeemService.cs` (`ProcessAsync` ~lines 194-260), `Kingshot-Utils/GiftCodes/Redeem/GiftCodeExpiryCheck.cs` (`RunAsync` ~lines 127-150)
- Test: `Kingshot-Utils.Tests/GiftCodes/RedeemExitsTests.cs` (create); update existing tests that call `Record`/`CoolDown` or construct `ExitStatus`.

**Interfaces (Produces; tasks 4 and 5 rely on them):**
```csharp
public interface IRedeemExits {
    IReadOnlyList<RedeemExit> All(SiteSettings s);                       // unchanged
    Task<RedeemExit?> NextAsync(SiteSettings s, CancellationToken ct);   // behaviour below
    void Release(RedeemExit via);                                        // NEW
    DateTime? ReadyAtUtc(SiteSettings s);                                // unchanged
    void CoolDown(RedeemExit via, SiteSettings s);                       // CHANGED: exits compute the rest
    void Record(RedeemExit via, RedeemAnswer answer, TimeSpan duration); // CHANGED: duration added
    void ClearCoolDowns();                                               // also resets consecutive problems
    IReadOnlyList<ExitStatus> Status(SiteSettings s);                    // ExitStatus gains `int ConsecutiveProblems` as LAST positional member
    int ReadyCount(SiteSettings s);                                      // NEW: exits not cooling now (busy ones count as ready)
    double? AverageCallSeconds();                                        // NEW: moving average over all exits; null until the first Record
}
```
Behaviour:
- `NextAsync`: under the lock pick, among exits neither cooling nor busy, the one with the fewest consecutive problems, round robin among equals (from `_next`); mark it busy; then, outside the lock, `pacer.WaitTurnAsync`; if that throws, release the exit and rethrow. If none is free: when every exit is cooling return null at once; when some non-cooling exit is busy, wait (a `TaskCompletionSource` completed by `Release`/`CoolDown`/`ClearCoolDowns`, honouring `ct`) and retry. Re-evaluate cooling after waking.
- `Release` clears busy and wakes waiters; releasing a non-busy exit is a no-op.
- `Record`: `Calls++`; RateLimited or `ExitProblem` -> `Problems++`, `ConsecutiveProblems++`; any other answer -> `ConsecutiveProblems = 0`; the duration feeds an exponential moving average (alpha 0.2; the first sample is the average).
- `CoolDown(via, s)`: rest = `min(base x 2^(consecutive-1), RedeemLimits.MaxRest(s))`, base = `Math.Clamp(s.GiftRedeemRetryDelayMinutes, 1, 1440)` minutes, consecutive = the exit's current count (0 treated as 1; exponent limited to 20 so it cannot overflow); `CoolingUntil = now + rest`. The cap wins even when below the base.
- `GiftRedeemService.ProcessAsync` and `GiftCodeExpiryCheck.RunAsync`: after `NextAsync` returns an exit, everything to the end of that row/iteration runs inside `try { ... } finally { exits.Release(exit); }` (including the early "queue paused" return); measure the call with `TimeProvider.GetTimestamp()` / `GetElapsedTime(start)` around `redeemer.RedeemAsync` and pass it to `Record`; replace `exits.CoolDown(exit, now + delay)` with `exits.CoolDown(exit, s)`.

- [ ] **Step 1: Failing tests** in `RedeemExitsTests.cs` (build via `RedeemEnv` services and `UseProxiesAsync`-style settings, or `new RedeemExits(protector, new NoWaitPacer(), clock)`):
```csharp
A_busy_exit_is_not_handed_out_again_until_released:
  // direct only
  var a = await exits.NextAsync(s, ct); var second = exits.NextAsync(s, ct);
  Assert.False(second.IsCompleted); exits.Release(a!);
  Assert.Same(a, await second.WaitAsync(TimeSpan.FromSeconds(5)));
All_cooling_returns_null_at_once_even_with_others_busy:
  // direct only: a = Next; CoolDown(a, s); Release(a); Assert.Null(await Next(...).WaitAsync(1s));
Cancelling_a_wait_for_a_free_exit_throws_OperationCanceled_and_the_holder_keeps_its_exit
Untried_proxies_come_before_a_proxy_that_just_failed:
  // 3 proxies, UseDirect=false: take p0, Record(p0, new RedeemAnswer(RedeemOutcome.RateLimited,"x"), 1s), CoolDown, Release,
  // advance the clock past the rest; two NextAsync calls (releasing between) give p1 then p2, never p0 first.
Healthy_answer_resets_consecutive_problems: two RateLimited Records -> Status.ConsecutiveProblems == 2; one Success -> 0.
Rest_doubles_up_to_the_cap: retry delay 10, cap 60: rests after 1..4 consecutive problems are 10, 20, 40, 60 minutes; with cap 15: 10 then 15.
Rest_does_not_overflow_with_many_problems: 100 ExitProblem Records then CoolDown -> rest equals the cap.
ReadyCount_and_AverageCallSeconds: durations 2 s then 4 s -> 2.4; null before any Record; ReadyCount drops by one when an exit is cooling.
Round_robin_among_equals: three fresh proxies come out p0, p1, p2 in order when each is released between calls.
```
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~RedeemExitsTests"`; expect compile FAIL.
- [ ] **Step 3:** Implement as above; add `ConsecutiveProblems` to `State` and `ExitStatus`; update the service and expiry check; fix existing tests' compile errors.
- [ ] **Step 4:** Run `--filter "FullyQualifiedName~Redeem"`; expect PASS (existing `Slow_down_rests_only...` and `Runs_pause_only_when_every_connection_is_resting...` keep their meaning).
- [ ] **Step 5:** Commit `Auto-redeem: one call per exit at a time, healthy exits first, doubling rest`.

---

### Task 4: Parallel batch

**Files:**
- Modify: `Kingshot-Utils/GiftCodes/Redeem/GiftCodeRedeemJobs.cs` (`RunBatchAsync` only)
- Modify: `Kingshot-Utils.Tests/GiftCodes/RedeemEnv.cs` (`FakeRedeemer`: add `int MaxConcurrent` and `int MaxConcurrentPerGovernor` high-water marks and an optional `Func<string, Task>? Hold` gate called with the governor id; existing members keep working)
- Test: `Kingshot-Utils.Tests/GiftCodes/RedeemRunTests.cs`

**Interfaces:**
- Consumes: `RedeemLimits.Parallel(SiteSettings)` (task 1), `IRedeemExits.NextAsync/Release` (task 3).
- Produces: `internal Task<int> RunBatchAsync(CancellationToken ct)`, signature unchanged.

- [ ] **Step 1: Failing tests** (use `UseProxiesAsync` with 4 proxies and `GiftRedeemUseDirect = false` unless stated; set `GiftRedeemParallelCalls` per test):
  - `Calls_run_in_parallel_up_to_the_setting`: 6 players, parallel 3, every call held on a gate; start `RunBatchAsync`; wait (short polls with `WaitAsync` timeout) until `Game.Calls.Count == 3`, assert it stays 3; open the gate -> handled 6 and `Game.MaxConcurrent == 3`.
  - `One_connection_serialises_without_pausing`: direct only, parallel 16, 5 players: handled 5, `MaxConcurrent == 1`, queue not paused.
  - `The_same_governor_is_never_in_flight_twice`: one player, two published codes, parallel 8: `MaxConcurrentPerGovernor == 1`, handled 2, both rows `success`.
  - `NeedsManual_stops_new_rows_but_lets_in_flight_finish`: parallel 2, 6 players, first call answers NeedsManual while the second is held; after releasing, `Game.Calls.Count <= 2`, `handled == Game.Calls.Count`, both in-flight rows have a final status, queue paused.
  - `Paused_queue_after_a_rate_limit_starts_no_new_rows`: direct only, first answer RateLimited -> handled 1 and no further calls.
  - Existing serial tests keep passing.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~RedeemRunTests"`; new tests FAIL.
- [ ] **Step 3:** In `RunBatchAsync` keep the leadership/enabled/paused checks and the batch size; then run `RedeemLimits.Parallel(s)` worker tasks (`Task.WhenAll`) over a shared pending list guarded by a lock. A worker takes the first pending row whose governor id is not in flight; if rows remain but all belong to in-flight governors it waits on a signal raised when any row finishes (no busy loop); it ends when nothing is pending. A shared stop flag, set after `NeedsManual` or after a null/RateLimited/Failed outcome when `StateAsync(...).IsPaused(now)`, makes workers take no new rows. `handled` increments atomically per finished row. In-flight rows get the original token (no linked cancelling token). A worker exception must not strand the other workers.
- [ ] **Step 4:** Run `--filter "FullyQualifiedName~Redeem"`; expect PASS.
- [ ] **Step 5:** Commit `Auto-redeem: run calls in parallel`.

---

### Task 5: Honest estimate

**Files:**
- Create: `Kingshot-Utils/GiftCodes/Redeem/RedeemEstimate.cs`
- Modify: `Kingshot-Utils/Controllers/AdminGiftRedeemController.cs` (`AdminGiftRedeemPageModel.CallsPerMinute` and where the model is built, ~line 258), `Kingshot-Utils/Views/AdminGiftRedeem/Index.cshtml` (line 25 and the estimate tile, ~line 62)
- Modify: `Kingshot-Utils/Resources/SharedResource.resx`, `SharedResource.ar.resx` (new key `Admin.GiftRedeem.EstimateRate`)
- Test: `Kingshot-Utils.Tests/GiftCodes/RedeemEstimateTests.cs` (create); one assertion in `RedeemPagesTests.cs`

**Interfaces:**
- Consumes: `IRedeemExits.ReadyCount(s)`, `AverageCallSeconds()`, `RedeemLimits.Parallel(s)`.
- Produces:
```csharp
public static class RedeemEstimate {
    public const double DefaultCallSeconds = 5;
    public static int CallsPerMinute(int readyExits, int perMinute, int parallelCalls, double? averageCallSeconds);
    public static long Minutes(long pendingWork, int callsPerMinute); // ceiling; 0 work -> 0
}
```
`CallsPerMinute` = `max(1, floor(min(max(1, readyExits) x clamp(perMinute, 1, 60), clamp(parallelCalls, 1, 64) x 60 / avg)))`; `avg` is 5 when null or not positive.

- [ ] **Step 1: Failing tests** (exact cases):
```csharp
Assert.Equal(192, RedeemEstimate.CallsPerMinute(598, 30, 16, null));
Assert.Equal(480, RedeemEstimate.CallsPerMinute(598, 30, 16, 2.0));
Assert.Equal(60,  RedeemEstimate.CallsPerMinute(2, 30, 16, 5));     // exits are the limit
Assert.Equal(30,  RedeemEstimate.CallsPerMinute(0, 30, 16, 5));     // ready exits floored at 1
Assert.Equal(600, RedeemEstimate.CallsPerMinute(10, 60, 200, 5));   // parallel clamps to 64: min(600, 768)
Assert.Equal(192, RedeemEstimate.CallsPerMinute(598, 30, 16, 0));   // zero average falls back to 5
Assert.Equal(2, RedeemEstimate.Minutes(262, 192));
Assert.Equal(0, RedeemEstimate.Minutes(0, 192));
Assert.Equal(1, RedeemEstimate.Minutes(1, 1000));
```
Page test: with 3 proxies and default settings the rendered `data-stat="estimate"` tile shows the minutes computed by `RedeemEstimate` and the "calls a minute" hint.
- [ ] **Step 2:** Run `--filter "FullyQualifiedName~RedeemEstimate"`; expect compile FAIL.
- [ ] **Step 3:** Implement `RedeemEstimate`; the controller computes calls per minute from `exits.ReadyCount`, `exits.AverageCallSeconds()` and the settings and passes it to the page model (replacing the old `CallsPerMinute` property); the view only formats via `RedeemEstimate.Minutes(Model.PendingWork, Model.CallsPerMinute)`, keeps `Admin.GiftRedeem.Minutes` and `Admin.GiftRedeem.Estimate`, and adds a `<small>` with `Admin.GiftRedeem.EstimateRate` = "at about {0} calls a minute" (Arabic: a real translation).
- [ ] **Step 4:** Run `--filter "FullyQualifiedName~Redeem"` and `--filter "FullyQualifiedName~Localization"`; expect PASS.
- [ ] **Step 5:** Commit `Auto-redeem: estimate from what the connections can really do`.
