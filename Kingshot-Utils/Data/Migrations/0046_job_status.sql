CREATE TABLE job_status (
    job VARCHAR(40) NOT NULL PRIMARY KEY,
    state VARCHAR(16) NOT NULL,
    started_utc DATETIME(6) NULL,
    last_success_utc DATETIME(6) NULL,
    last_error VARCHAR(500) NULL,
    last_error_utc DATETIME(6) NULL,
    next_run_utc DATETIME(6) NULL,
    backlog BIGINT NULL,
    node VARCHAR(100) NULL,
    updated_utc DATETIME(6) NOT NULL
);
