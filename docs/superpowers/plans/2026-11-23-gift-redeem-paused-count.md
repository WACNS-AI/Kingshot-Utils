# Auto-redeem: count paused IDs separately from waiting

Spec (owner-approved in chat 2026-11-23): Admin > Auto-redeem > "Progress per code" Waiting counts queued rows of paused
players too, so SAYHIHI shows Waiting 1 while the "Redemptions waiting" tile shows 0. Waiting must exclude paused
players (same rule as the tile); a new Paused count shows queued rows of paused players, right after Waiting.

Ruling: a queued row whose player row no longer exists counts as neither Waiting nor Paused (it can never run, matching
the tile's inner JOIN). Cost if wrong: such orphan rows are invisible in this table until the next cleanup.

## Task 1: Query and record (Kingshot-Utils/GiftCodes/Redeem/GiftRedeemService.cs)
- Add `long Paused` to `CodeProgress` right after `Queued`.
- In `ProgressAsync` and `ProgressForCodeAsync`: LEFT JOIN `gift_code_players p ON p.governor_id = r.governor_id`;
  `Queued` = `SUM(r.status='queued' AND p.paused = FALSE)`, `Paused` = `SUM(r.status='queued' AND p.paused = TRUE)`
  (NULL p, i.e. deleted player, is neither). Other columns unchanged.
- Tests in Kingshot-Utils.Tests/GiftCodes (follow RedeemRunTests / RedeemListFilterTests real-DB pattern): unpaused queued
  -> Queued 1/Paused 0; paused queued -> 0/1; deleted-player queued -> 0/0; also for ProgressForCodeAsync.
- Run: `dotnet test --artifacts-path .testbuild --filter <name> -- xUnit.MaxParallelThreads=2`.

## Task 2: Admin view and text
- `Views/AdminGiftRedeem/Index.cshtml`: header column after Waiting, cell `@Num(p.Paused)` (plain number, the claims list
  has no paused filter), `title` tooltip on the header. Check other CodeProgress users (CodeClaims view, redeem-now result).
- New resource keys en + Arabic in both resx: header "Paused" / "متوقفة"; tooltip "Waiting for IDs you paused; they run
  again when you resume the ID." / "بانتظار معرّفات أوقفتها؛ تُستكمل عند استئناف المعرّف."
- Test that the page renders the Paused header and the value (follow any existing view/page test pattern; else render
  through the controller/test host used by other admin page tests).

## Task 3: Spec note (done by the controller)
- Bullet in section 6.6 of docs/superpowers/specs/2026-11-23-kingdom-command-rebrand-design.md.
