-- The API-event mapping (S2-5): which of the owner's event types a name from the game's calendar stands for, the names that matched
-- nothing (the owner's "needs you" list), and the once-only markers of the schedule reminders. The columns the job writes on
-- events (origin, api_name_key, api_kid, reminder_minutes) came with the schedule model (0060).
CREATE TABLE IF NOT EXISTS schedule_mappings (
    id BIGINT AUTO_INCREMENT PRIMARY KEY,
    match_kind ENUM('exact','contains','regex') NOT NULL DEFAULT 'exact',
    pattern VARCHAR(200) NOT NULL,
    category VARCHAR(80) NULL,
    event_type_id BIGINT NOT NULL,
    create_event BOOLEAN NOT NULL DEFAULT TRUE,
    create_hunt BOOLEAN NOT NULL DEFAULT FALSE,
    lead_minutes INT NULL,
    enabled BOOLEAN NOT NULL DEFAULT TRUE,
    sort_order INT NOT NULL DEFAULT 0,
    created_utc DATETIME(6) NOT NULL,
    updated_utc DATETIME(6) NOT NULL,
    KEY ix_schedule_map_order (sort_order, id),
    CONSTRAINT fk_schedule_map_type FOREIGN KEY (event_type_id) REFERENCES event_types(id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE IF NOT EXISTS schedule_unmapped (
    name_key VARCHAR(160) COLLATE utf8mb4_bin NOT NULL,
    kid INT NOT NULL,
    first_seen_utc DATETIME(6) NOT NULL,
    last_seen_utc DATETIME(6) NOT NULL,
    seen_count INT NOT NULL DEFAULT 1,
    dismissed BOOLEAN NOT NULL DEFAULT FALSE,
    PRIMARY KEY (name_key, kid),
    KEY ix_schedule_unmapped_seen (last_seen_utc)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE IF NOT EXISTS schedule_reminders_sent (
    item_key VARCHAR(255) NOT NULL,
    lead_minutes INT NOT NULL,
    sent_utc DATETIME(6) NOT NULL,
    PRIMARY KEY (item_key, lead_minutes),
    KEY ix_sched_rem_sent (sent_utc)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
