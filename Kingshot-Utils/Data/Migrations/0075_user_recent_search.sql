-- What a signed-in visitor opened from the search (S3-c). The label is the display name at the time and is re-read from the index
-- when written, never taken from the client. Deleted with the account; trimmed to search.recents_max rows per user on write.
CREATE TABLE user_recent_search (
    user_id BIGINT NOT NULL,
    kind VARCHAR(10) NOT NULL,
    ref_key VARCHAR(40) NOT NULL,
    label VARCHAR(100) NOT NULL,
    used_utc DATETIME(6) NOT NULL,
    PRIMARY KEY (user_id, kind, ref_key),
    KEY ix_user_recent_search_used (user_id, used_utc),
    CONSTRAINT fk_user_recent_search_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
