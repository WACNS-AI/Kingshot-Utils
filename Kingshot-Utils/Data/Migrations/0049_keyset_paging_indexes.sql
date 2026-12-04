-- Keyset paging of the log lists (traffic, errors, app log, site requests, audit, registered IDs, claims) reads
-- "(utc, id) older than the cursor" in place of OFFSET. request_log, error_log, app_log, site_requests, audit_log and
-- gift_code_players already have a key led by the time column (ix_*_utc, ix_gift_code_players_created); InnoDB adds the
-- primary key to every secondary key, so those keys already hold (utc, id) and (created_utc, governor_id) in order.
-- The tests EXPLAIN each query to prove it. The claims list was the one without: it filters one code and one status and
-- then orders by updated_utc, which the (status, next_attempt_utc) and primary keys cannot serve. Its primary key
-- (code_id, governor_id) supplies the governor_id tie-break after the new key's three columns.
-- The build is in place and online in MySQL 8, so the migration does not hold start-up.
CREATE INDEX ix_gift_code_redemptions_claims ON gift_code_redemptions (code_id, status, updated_utc);
