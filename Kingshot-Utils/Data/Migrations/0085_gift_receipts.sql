-- "Claimed for you" receipts (S7-i). via says who caused a redemption: the auto-redeem queue, a Claim all / Redeem now run,
-- or the owner's inline redeem. Only queue results are receipts. redeemed_utc is when a success happened (updated_utc moves on).
-- Numbered 0085 (the Q1 plan said 0082; 0075 to 0084 went to other PRs first).
ALTER TABLE gift_code_redemptions
    ADD COLUMN via ENUM('queue','run','owner') NOT NULL DEFAULT 'queue',
    ADD COLUMN redeemed_utc DATETIME(6) NULL,
    ADD KEY ix_gcr_receipts (governor_id, redeemed_utc);

UPDATE gift_code_redemptions SET redeemed_utc = updated_utc WHERE status = 'success' AND redeemed_utc IS NULL;

-- Rows a button press or a Claim all run actually processed are not "claimed automatically". Entries the run skipped
-- (or never reached: no result) did not touch the row, so the queue's own results keep their receipts.
UPDATE gift_code_redemptions r
    JOIN claim_runs cr ON cr.governor_id = r.governor_id
    JOIN claim_run_codes cc ON cc.run_id = cr.id AND cc.code_id = r.code_id AND cc.result IS NOT NULL AND cc.result <> 'Skipped'
SET r.via = 'run';

-- When this user last looked at the receipts panel.
CREATE TABLE gift_receipt_seen (
    user_id BIGINT NOT NULL PRIMARY KEY,
    seen_utc DATETIME(6) NOT NULL,
    CONSTRAINT fk_gift_receipt_seen_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
