CREATE TABLE stored_resources (
    -- Binary collation: keys are case- and accent-sensitive (alliance tags are). 760 chars x 4 bytes fits the 3072-byte index limit.
    resource_key VARCHAR(760) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL PRIMARY KEY,
    kind VARCHAR(20) NOT NULL,
    payload LONGTEXT NOT NULL,
    status VARCHAR(20) NOT NULL,
    fetched_utc DATETIME(6) NOT NULL,
    data_age_seconds INT NOT NULL DEFAULT 0,
    api_key_id INT NULL,
    refreshed_by_user_id BIGINT NULL,
    KEY ix_stored_resources_kind_fetched (kind, fetched_utc)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
