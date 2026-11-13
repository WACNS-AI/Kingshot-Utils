CREATE TABLE refresh_log (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    -- Binary collation and the full key width: keys are case-sensitive and can be up to 760 characters (see stored_resources).
    resource_key VARCHAR(760) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
    user_id BIGINT NULL,
    ip VARCHAR(45) NULL,
    -- The break-glass Admin cookie has no user id; its rows must not eat the guest allowance of the same IP.
    is_owner TINYINT(1) NOT NULL DEFAULT 0,
    requested_utc DATETIME(6) NOT NULL,
    -- inflight (counts toward the cap while the API call runs), ok, failed, pending, notfound, or a block: toosoon, cap, nokey, denied.
    outcome VARCHAR(20) NOT NULL,
    KEY ix_refresh_log_user_requested (user_id, requested_utc),
    KEY ix_refresh_log_ip_requested (ip, requested_utc),
    KEY ix_refresh_log_requested (requested_utc)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
