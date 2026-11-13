-- Every admin action and sign-in event: who (account, break-glass cookie, or nobody yet), from where, what, and how it ended.
CREATE TABLE audit_log (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    utc DATETIME(6) NOT NULL,
    actor_user_id BIGINT NULL,
    actor_name VARCHAR(100) NULL,
    actor_admin_cookie TINYINT(1) NOT NULL DEFAULT 0,
    ip VARCHAR(45) NULL,
    action VARCHAR(80) NOT NULL,
    target VARCHAR(200) NULL,
    details TEXT NULL,
    outcome VARCHAR(80) NULL,
    KEY ix_audit_log_utc (utc),
    KEY ix_audit_log_action_utc (action, utc),
    KEY ix_audit_log_actor_utc (actor_user_id, utc),
    KEY ix_audit_log_ip_utc (ip, utc)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
