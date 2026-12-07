-- Game-data tables (S2-7): costs, prerequisites and KvK day themes the Advisor and later pages read, editable by the owner.
-- The rows are seeded at start by GameDataSeeder (C#), not here, so a test can compare them with the figures they came from.
CREATE TABLE IF NOT EXISTS game_tables (
    id INT AUTO_INCREMENT PRIMARY KEY,
    slug VARCHAR(60) NOT NULL UNIQUE,
    names JSON NOT NULL,
    descriptions JSON NULL,
    columns_json JSON NOT NULL,
    source_text VARCHAR(300) NULL,
    source_url VARCHAR(300) NULL,
    checked_on DATE NULL,
    license_note VARCHAR(300) NULL,
    sort_order INT NOT NULL DEFAULT 0,
    updated_utc DATETIME(6) NOT NULL,
    updated_by VARCHAR(60) NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE IF NOT EXISTS game_rows (
    table_id INT NOT NULL,
    row_key VARCHAR(80) NOT NULL,
    position INT NOT NULL DEFAULT 0,
    data_json JSON NOT NULL,
    PRIMARY KEY (table_id, row_key),
    CONSTRAINT fk_game_rows_table FOREIGN KEY (table_id) REFERENCES game_tables(id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE IF NOT EXISTS game_row_history (
    id BIGINT AUTO_INCREMENT PRIMARY KEY,
    table_id INT NOT NULL,
    row_key VARCHAR(80) NOT NULL,
    old_json JSON NULL,
    new_json JSON NULL,
    changed_utc DATETIME(6) NOT NULL,
    changed_by VARCHAR(60) NULL,
    KEY ix_game_row_history (table_id, id),
    KEY ix_game_row_history_changed (changed_utc)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
