-- Gift-code status pages now need sign-in and show only the account's own linked governor (owner decision, 2026-11-16).
-- IDs that anonymous visitors registered themselves are paused until the account holding the ID registers it again;
-- IDs the owner added (by hand or from alliance rosters) keep running.
UPDATE gift_code_players
SET paused = TRUE, paused_reason = 'reregister', updated_utc = UTC_TIMESTAMP(6)
WHERE source = 'self' AND paused = FALSE;
