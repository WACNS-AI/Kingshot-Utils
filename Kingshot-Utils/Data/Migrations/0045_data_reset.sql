-- Owner "start from zero": one row says whether a data wipe is running (a lease every node respects), which groups it
-- clears and how far it is. Search rebuild gets a stop flag any node can set.
CREATE TABLE data_reset_state (
    id TINYINT UNSIGNED NOT NULL PRIMARY KEY,
    lease_token CHAR(32) NULL,
    lease_until_utc DATETIME(6) NULL,
    state VARCHAR(10) NOT NULL,
    group_names VARCHAR(200) NULL,
    tables_done INT NOT NULL DEFAULT 0,
    tables_total INT NOT NULL DEFAULT 0,
    current_table VARCHAR(64) NULL,
    started_utc DATETIME(6) NULL,
    finished_utc DATETIME(6) NULL,
    error TEXT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

INSERT INTO data_reset_state (id, state) VALUES (1, 'Idle');

ALTER TABLE search_rebuild_state ADD COLUMN stop_requested TINYINT(1) NOT NULL DEFAULT 0;
