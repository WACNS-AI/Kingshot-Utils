-- Email + password sign-in: one credential row per account that signs in by email, and the one-time set-password links.
-- password_hash stays NULL until the person redeems a link, so the email is reserved from the moment the owner adds it.
CREATE TABLE user_passwords (
    user_id BIGINT NOT NULL PRIMARY KEY,
    email VARCHAR(254) COLLATE utf8mb4_0900_as_ci NOT NULL,
    password_hash VARCHAR(500) NULL,
    created_utc DATETIME(6) NOT NULL,
    updated_utc DATETIME(6) NOT NULL,
    failed_count INT NOT NULL DEFAULT 0,
    failed_window_utc DATETIME(6) NULL,
    locked_until_utc DATETIME(6) NULL,
    UNIQUE KEY ux_user_passwords_email (email),
    CONSTRAINT fk_user_passwords_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE password_links (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    user_id BIGINT NOT NULL,
    token_hash CHAR(64) NOT NULL,
    created_utc DATETIME(6) NOT NULL,
    expires_utc DATETIME(6) NOT NULL,
    used_utc DATETIME(6) NULL,
    revoked_utc DATETIME(6) NULL,
    created_by_user_id BIGINT NULL,
    UNIQUE KEY ux_password_links_token (token_hash),
    KEY ix_password_links_user (user_id),
    CONSTRAINT fk_password_links_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
