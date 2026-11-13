-- Every MightPulse data call the site made: who asked (visitor, refresh button, auto-refresh, home job, crawler,
-- admin), for what, how it ended, on which key, and the key's remaining daily quota right after (to see what was charged).
CREATE TABLE api_calls (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    utc DATETIME(6) NOT NULL,
    source VARCHAR(20) NOT NULL,
    kind VARCHAR(20) NOT NULL,
    resource_key VARCHAR(760) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
    status VARCHAR(20) NOT NULL,
    error VARCHAR(40) NULL,
    key_id INT NULL,
    remaining_day INT NULL,
    max_age_seconds INT NULL,
    KEY ix_api_calls_utc (utc),
    KEY ix_api_calls_source_utc (source, utc),
    KEY ix_api_calls_key_id (key_id, id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
