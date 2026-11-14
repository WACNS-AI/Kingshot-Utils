-- Owner-login failures per IP, shared by every node of the site (was an in-memory dictionary per process).
CREATE TABLE login_failures (
    ip VARCHAR(45) NOT NULL PRIMARY KEY,
    failures INT NOT NULL,
    locked_until DATETIME(6) NULL,
    updated_utc DATETIME(6) NOT NULL,
    KEY ix_login_failures_updated (updated_utc)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
