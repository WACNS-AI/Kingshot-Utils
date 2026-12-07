-- Change feed (S4-a): one row per detected change of a player or an alliance, written by ChangeDetectionJob from stored snapshots.
-- Stored (not computed on read) so alerts have stable ids. The unique key makes detection idempotent: a snapshot corrected later the
-- same day rewrites the event in place. Pruned by changes.keep_days; rows about a player are deleted when the player opts out.
CREATE TABLE change_events (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    entity_kind ENUM('player','alliance') NOT NULL,
    entity_id BIGINT NOT NULL,
    subject_uid BIGINT NOT NULL DEFAULT 0,
    kind VARCHAR(24) NOT NULL,
    day DATE NOT NULL,
    prev_day DATE NULL,
    kid INT NULL,
    severity TINYINT NOT NULL DEFAULT 0,
    value_from VARCHAR(100) NULL,
    value_to VARCHAR(100) NULL,
    delta BIGINT NULL,
    pct DECIMAL(8,2) NULL,
    detected_utc DATETIME(6) NOT NULL,
    UNIQUE KEY ux_change_events (entity_kind, entity_id, kind, day, subject_uid),
    KEY ix_change_events_entity (entity_kind, entity_id, id),
    KEY ix_change_events_subject (subject_uid, id),
    KEY ix_change_events_day (day, id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
