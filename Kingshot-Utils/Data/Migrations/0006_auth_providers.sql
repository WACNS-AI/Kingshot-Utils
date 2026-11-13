CREATE TABLE auth_providers (
    provider VARCHAR(20) NOT NULL PRIMARY KEY,
    enabled BOOL NOT NULL DEFAULT 0,
    client_id VARCHAR(300) NULL,
    encrypted_secret TEXT NULL,
    updated_utc DATETIME(6) NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
