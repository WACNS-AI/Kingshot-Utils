-- Removal receipts (S8-e). receipt_hash, source and user_id came with 0058 (the receipt token's SHA-256, where the request came from, who filed it).
-- decision_note is the owner's optional note to the requester, shown on the private status page. cleared_json is what accepting the request deleted:
-- {"search_players":1,"stored_resources":2,...}, counts only, no names. The retention sweep clears contact and ip privacy.removal.contact_keep_days
-- after a decision and deletes the row privacy.removal.receipt_keep_days after it (the player_removals entry stays: it is what honours the opt-out).
-- MigrationRunner applies this file step by step (each column and the index only if missing), like 0058: a factory reset keeps this table.
-- Numbered 0088 (the Q1 plan said 0070; 0059 to 0087 went to other PRs first). No backfill: older rows have no token.
ALTER TABLE player_removal_requests
    ADD COLUMN decision_note VARCHAR(300) NULL,
    ADD COLUMN cleared_json JSON NULL,
    ADD KEY ix_removal_requests_decided (decided_utc);
