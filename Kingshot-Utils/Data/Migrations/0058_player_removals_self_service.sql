-- Self-service opt-out (S1-7). `source` says who put a player on the removal list: 'owner' (the owner accepted a request) or
-- 'self' (the verified holder's own request was accepted at once; only these can be undone by the holder).
-- The request columns hold the receipt token's SHA-256 (the token itself is never stored), where the request came from
-- ('form' = the public form, 'self' = accepted at once for the verified holder) and the signed-in account that filed it.
-- MigrationRunner applies this file step by step (each column and the index only if missing), so a half-applied run can resume.
-- Numbered 0058 (the Q1 plan said 0055; 0055 to 0057 were taken by other Q1 work first).
ALTER TABLE player_removals ADD COLUMN source VARCHAR(12) NOT NULL DEFAULT 'owner';
ALTER TABLE player_removal_requests
    ADD COLUMN receipt_hash CHAR(64) NULL,
    ADD COLUMN source VARCHAR(12) NOT NULL DEFAULT 'form',
    ADD COLUMN user_id BIGINT NULL,
    ADD UNIQUE KEY ux_removal_receipt (receipt_hash);
