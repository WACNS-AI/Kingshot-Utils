-- The notifier core (S6-1): one message per thing that happened, one delivery per recipient and channel, the user's sparse
-- choices, their quiet hours and the owner's text overrides. Planned as 0064, renumbered 0067 by the Q1 train.
CREATE TABLE notification_message (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    type_key VARCHAR(40) NOT NULL,
    dedupe_key VARCHAR(120) NOT NULL,
    scope ENUM('users','user','targets','owner') NOT NULL,
    scope_ref VARCHAR(120) NULL,
    args JSON NOT NULL,
    url VARCHAR(300) NULL,
    subject_governor_id VARCHAR(20) NULL,
    event_utc DATETIME(6) NULL,
    expires_utc DATETIME(6) NOT NULL,
    state ENUM('pending','fanned','cancelled') NOT NULL DEFAULT 'pending',
    created_utc DATETIME(6) NOT NULL,
    UNIQUE KEY ux_notification_message_dedupe (type_key, dedupe_key),
    KEY ix_notification_message_state (state, created_utc),
    KEY ix_notification_message_subject (subject_governor_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- One delivery per message, channel, recipient and subject player: the unique key is the dedup guard for fan-out retries, and
-- the subject is part of it so one account holding two governors gets one receipt (or lineup slot) per governor.
CREATE TABLE notification_delivery (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    message_id BIGINT NOT NULL,
    channel VARCHAR(20) NOT NULL,
    user_id BIGINT NULL,
    target_id BIGINT NULL,
    args JSON NULL,
    subject_governor_id VARCHAR(20) NULL,
    status ENUM('queued','deferred','sent','failed','skipped') NOT NULL,
    priority TINYINT NOT NULL DEFAULT 5,
    skip_reason VARCHAR(30) NULL,
    deliver_after_utc DATETIME(6) NOT NULL,
    attempts INT NOT NULL DEFAULT 0,
    last_error VARCHAR(200) NULL,
    sent_utc DATETIME(6) NULL,
    read_utc DATETIME(6) NULL,
    created_utc DATETIME(6) NOT NULL,
    recipient_key VARCHAR(64) AS (COALESCE(CONCAT('u', user_id, ':', COALESCE(subject_governor_id, '')), CONCAT('t', target_id))) STORED,
    UNIQUE KEY ux_delivery_once (message_id, channel, recipient_key),
    KEY ix_delivery_due (status, deliver_after_utc, priority),
    KEY ix_delivery_cap (user_id, channel, sent_utc),
    KEY ix_delivery_inbox (user_id, channel, id),
    KEY ix_delivery_message (message_id),
    KEY ix_delivery_target (target_id, created_utc),
    KEY ix_delivery_subject (subject_governor_id),
    KEY ix_delivery_created (created_utc),
    CONSTRAINT fk_delivery_message FOREIGN KEY (message_id) REFERENCES notification_message (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- Sparse: a row exists only where the user changed the type's default for a channel.
CREATE TABLE notification_pref (
    user_id BIGINT NOT NULL,
    type_key VARCHAR(40) NOT NULL,
    channel VARCHAR(20) NOT NULL,
    enabled BOOLEAN NOT NULL,
    PRIMARY KEY (user_id, type_key, channel),
    CONSTRAINT fk_notification_pref_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE notification_user_settings (
    user_id BIGINT NOT NULL PRIMARY KEY,
    quiet_enabled BOOLEAN NOT NULL DEFAULT FALSE,
    quiet_start_min SMALLINT NOT NULL DEFAULT 1380,
    quiet_end_min SMALLINT NOT NULL DEFAULT 420,
    hide_details BOOLEAN NOT NULL DEFAULT FALSE,
    schedule_scope ENUM('mine','kingdom','all') NOT NULL DEFAULT 'mine',
    updated_utc DATETIME(6) NOT NULL,
    CONSTRAINT fk_notification_user_settings_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- The owner's override of a type's title and body per language. Empty means the resource text applies.
CREATE TABLE notification_template (
    type_key VARCHAR(40) NOT NULL,
    culture VARCHAR(10) NOT NULL,
    title VARCHAR(120) NOT NULL DEFAULT '',
    body VARCHAR(300) NOT NULL DEFAULT '',
    updated_utc DATETIME(6) NOT NULL,
    PRIMARY KEY (type_key, culture)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
