CREATE TABLE search_rebuild_state (
    id TINYINT UNSIGNED NOT NULL PRIMARY KEY,
    lease_token CHAR(32) NULL,
    lease_until_utc DATETIME(6) NULL,
    state VARCHAR(10) NOT NULL,
    processed BIGINT NOT NULL DEFAULT 0,
    total BIGINT NULL,
    started_utc DATETIME(6) NULL,
    finished_utc DATETIME(6) NULL,
    error TEXT NULL
);

INSERT INTO search_rebuild_state (id, state) VALUES (1, 'Idle');
