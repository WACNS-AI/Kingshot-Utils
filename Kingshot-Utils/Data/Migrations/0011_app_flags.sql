-- One-time markers that must survive restarts (for example "the configured MightPulse key was imported").
CREATE TABLE app_flags (
    name VARCHAR(60) NOT NULL PRIMARY KEY,
    set_utc DATETIME(6) NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
