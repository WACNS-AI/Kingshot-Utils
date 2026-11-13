-- The crawler's work list: one row per resource to fetch, due at due_utc. Survives restarts.
CREATE TABLE crawl_queue (
    resource_key VARCHAR(760) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL PRIMARY KEY,
    kind VARCHAR(20) NOT NULL,
    due_utc DATETIME(6) NOT NULL,
    attempts INT NOT NULL DEFAULT 0,
    last_attempt_utc DATETIME(6) NULL,
    last_outcome VARCHAR(30) NULL,
    discovered_utc DATETIME(6) NOT NULL,
    KEY ix_crawl_queue_due (due_utc),
    KEY ix_crawl_queue_kind_due (kind, due_utc)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- API calls the crawler made per UTC day (its daily budget).
CREATE TABLE crawl_calls (
    day DATE NOT NULL PRIMARY KEY,
    calls INT NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- Small named values the crawler keeps between runs (where the all-kingdoms listing got to, when it finished).
CREATE TABLE crawl_state (
    name VARCHAR(60) NOT NULL PRIMARY KEY,
    value VARCHAR(200) NOT NULL,
    updated_utc DATETIME(6) NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
