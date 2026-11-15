-- Event sign-ups. The owner defines event types (names per language, teams and rows, questions, an optional repeat
-- rule); each event is one instance of a type with its own sign-up code. Members sign up with a governor ID and edit
-- their entry with a token only they hold (stored here as its SHA-256). Lineup slots and attendance are used by the
-- lineup tools; all tables of the feature live in this one migration.
CREATE TABLE event_types (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    slug VARCHAR(40) NOT NULL,
    names JSON NOT NULL,
    descriptions JSON NULL,
    enabled BOOLEAN NOT NULL DEFAULT TRUE,
    sort_order INT NOT NULL DEFAULT 0,
    has_teams BOOLEAN NOT NULL DEFAULT FALSE,
    teams INT NOT NULL DEFAULT 1,
    rows_per_team INT NOT NULL DEFAULT 1,
    row_size INT NOT NULL DEFAULT 5,
    max_signups INT NOT NULL DEFAULT 0,
    deadline_minutes INT NOT NULL DEFAULT 60,
    duration_minutes INT NOT NULL DEFAULT 60,
    ask_availability BOOLEAN NOT NULL DEFAULT FALSE,
    ask_troop_type BOOLEAN NOT NULL DEFAULT FALSE,
    ask_troop_tier BOOLEAN NOT NULL DEFAULT FALSE,
    troop_tier_max INT NOT NULL DEFAULT 10,
    ask_truegold BOOLEAN NOT NULL DEFAULT FALSE,
    truegold_max INT NOT NULL DEFAULT 10,
    ask_note BOOLEAN NOT NULL DEFAULT TRUE,
    repeat_every_days INT NULL,
    repeat_first_utc DATETIME(6) NULL,
    created_utc DATETIME(6) NOT NULL,
    updated_utc DATETIME(6) NOT NULL,
    UNIQUE KEY ux_event_types_slug (slug)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- Defaults the owner edits in admin. Team sizes are a starting point, not game rules; no repeat rule is seeded because
-- each alliance picks its own times.
INSERT INTO event_types (slug, names, sort_order, has_teams, teams, rows_per_team, row_size, deadline_minutes, duration_minutes,
                         ask_availability, ask_troop_type, ask_troop_tier, ask_truegold, created_utc, updated_utc) VALUES
    ('bear-hunt', JSON_OBJECT('en', 'Bear Hunt', 'ar', 'صيد الدب'), 10, FALSE, 1, 1, 5, 30, 30,
        FALSE, TRUE, TRUE, FALSE, UTC_TIMESTAMP(6), UTC_TIMESTAMP(6)),
    ('swordland-showdown', JSON_OBJECT('en', 'Swordland Showdown', 'ar', 'مواجهة أرض السيوف'), 20, TRUE, 2, 4, 5, 720, 60,
        TRUE, TRUE, TRUE, TRUE, UTC_TIMESTAMP(6), UTC_TIMESTAMP(6)),
    ('tri-alliance-clash', JSON_OBJECT('en', 'Tri-Alliance Clash', 'ar', 'صدام التحالفات الثلاثة'), 30, TRUE, 1, 4, 5, 720, 60,
        TRUE, TRUE, TRUE, TRUE, UTC_TIMESTAMP(6), UTC_TIMESTAMP(6)),
    ('vikings-vengeance', JSON_OBJECT('en', 'Vikings Vengeance', 'ar', 'انتقام الفايكنج'), 40, FALSE, 1, 1, 5, 60, 30,
        TRUE, TRUE, FALSE, FALSE, UTC_TIMESTAMP(6), UTC_TIMESTAMP(6));

CREATE TABLE events (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    code CHAR(10) NOT NULL,
    type_id BIGINT NOT NULL,
    starts_utc DATETIME(6) NOT NULL,
    deadline_utc DATETIME(6) NOT NULL,
    ends_utc DATETIME(6) NOT NULL,
    note VARCHAR(500) NULL,
    from_rule BOOLEAN NOT NULL DEFAULT FALSE,
    cancelled BOOLEAN NOT NULL DEFAULT FALSE,
    closed BOOLEAN NOT NULL DEFAULT FALSE,
    reminded_utc DATETIME(6) NULL,
    lineup_published_utc DATETIME(6) NULL,
    lineup_updated_utc DATETIME(6) NULL,
    created_utc DATETIME(6) NOT NULL,
    UNIQUE KEY ux_events_code (code),
    UNIQUE KEY ux_events_type_start (type_id, starts_utc),
    KEY ix_events_starts (starts_utc),
    CONSTRAINT fk_events_type FOREIGN KEY (type_id) REFERENCES event_types (id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE event_signups (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    event_id BIGINT NOT NULL,
    governor_id VARCHAR(20) NOT NULL,
    nickname VARCHAR(64) NULL,
    kid INT NULL,
    alliance_tag VARCHAR(16) NULL,
    power BIGINT NULL,
    verified BOOLEAN NOT NULL DEFAULT FALSE,
    availability INT UNSIGNED NULL,
    troop_type VARCHAR(16) NULL,
    troop_tier INT NULL,
    truegold INT NULL,
    note VARCHAR(200) NULL,
    edit_token_hash CHAR(64) NULL,
    source ENUM('self','owner') NOT NULL,
    attendance ENUM('joined','no_show') NULL,
    created_utc DATETIME(6) NOT NULL,
    updated_utc DATETIME(6) NOT NULL,
    UNIQUE KEY ux_event_signups_player (event_id, governor_id),
    KEY ix_event_signups_governor (governor_id),
    CONSTRAINT fk_event_signups_event FOREIGN KEY (event_id) REFERENCES events (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE event_lineup_slots (
    event_id BIGINT NOT NULL,
    governor_id VARCHAR(20) NOT NULL,
    team INT NOT NULL,
    row_no INT NOT NULL,
    captain BOOLEAN NOT NULL DEFAULT FALSE,
    reason VARCHAR(40) NULL,
    PRIMARY KEY (event_id, governor_id),
    CONSTRAINT fk_event_lineup_event FOREIGN KEY (event_id) REFERENCES events (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
