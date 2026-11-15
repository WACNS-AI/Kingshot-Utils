-- Bear Hunt tracker. The owner records each hunt (optionally linked to the event it came from) and, per player,
-- whether they were expected, whether they joined, damage, rank and row. A player is keyed by governor ID when known,
-- otherwise by the trimmed, lower-cased name (player_key), so the same player lines up across hunts. Damage is
-- entered or imported by the owner: MightPulse has no Bear Hunt data. All tables of the feature live here.
CREATE TABLE bear_hunts (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    hunt_utc DATETIME(6) NOT NULL,
    event_id BIGINT NULL,
    trap INT NULL,
    note VARCHAR(500) NULL,
    created_utc DATETIME(6) NOT NULL,
    updated_utc DATETIME(6) NOT NULL,
    KEY ix_bear_hunts_time (hunt_utc),
    CONSTRAINT fk_bear_hunts_event FOREIGN KEY (event_id) REFERENCES events (id) ON DELETE SET NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE bear_hunt_entries (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    hunt_id BIGINT NOT NULL,
    player_key VARCHAR(90) NOT NULL,
    governor_id VARCHAR(20) NULL,
    name VARCHAR(64) NULL,
    expected BOOLEAN NOT NULL DEFAULT FALSE,
    joined BOOLEAN NULL,
    damage BIGINT NULL,
    rank_no INT NULL,
    row_no INT NULL,
    created_utc DATETIME(6) NOT NULL,
    updated_utc DATETIME(6) NOT NULL,
    UNIQUE KEY ux_bear_hunt_entries_player (hunt_id, player_key),
    KEY ix_bear_hunt_entries_governor (governor_id),
    CONSTRAINT fk_bear_hunt_entries_hunt FOREIGN KEY (hunt_id) REFERENCES bear_hunts (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
