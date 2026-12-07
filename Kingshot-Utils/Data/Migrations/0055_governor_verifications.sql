-- "Verified" as a fact of its own, independent of claims: an account proved it controls a governor ID (an approved claim,
-- and later a rename-code check, a screenshot reading or an owner grant). A row counts only while it is not revoked and
-- the pair is still the account's current governor_links row; unlinking never revokes, linking back restores it. A row is
-- revoked only when someone else wins the ID (claimed-away, superseded) or the owner revokes it (owner).
-- Numbered 0055 (the Q1 plan said 0052; 0052-0054 were used by other work first).
CREATE TABLE governor_verifications (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    user_id BIGINT NOT NULL,
    governor_id VARCHAR(20) NOT NULL,
    method VARCHAR(20) NOT NULL,
    source_claim_id BIGINT NULL,
    verified_utc DATETIME(6) NOT NULL,
    revoked_utc DATETIME(6) NULL,
    revoked_reason VARCHAR(40) NULL,
    KEY ix_gv_user (user_id, revoked_utc),
    KEY ix_gv_governor (governor_id, revoked_utc),
    UNIQUE KEY ux_gv_pair (user_id, governor_id),
    CONSTRAINT fk_gv_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- Backfill: every approved claim whose claimant still holds that ID (one row per pair, the latest claim).
INSERT INTO governor_verifications (user_id, governor_id, method, source_claim_id, verified_utc)
SELECT c.claimant_user_id, c.governor_id, 'claim', MAX(c.id), MAX(c.decided_utc)
FROM governor_claims c
JOIN governor_links l ON l.user_id = c.claimant_user_id AND l.governor_id = c.governor_id
WHERE c.status = 'approved' AND c.decided_utc IS NOT NULL
GROUP BY c.claimant_user_id, c.governor_id;
