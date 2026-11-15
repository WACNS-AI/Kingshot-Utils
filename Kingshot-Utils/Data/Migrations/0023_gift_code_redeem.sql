-- Gift-code auto-redeem. Players register a governor ID (themselves, or the owner for an alliance roster, or the
-- scheduled roster sync). One gift_code_redemptions row per code per player holds the result; queued rows are the
-- work left, so a restart resumes where it stopped. gift_redeem_state is one row: a pause every node respects.
CREATE TABLE gift_code_players (
    governor_id VARCHAR(20) NOT NULL PRIMARY KEY,
    kid INT NULL,
    nickname VARCHAR(64) NULL,
    alliance_tag VARCHAR(16) NULL,
    source ENUM('self','owner','sync') NOT NULL,
    paused BOOLEAN NOT NULL DEFAULT FALSE,
    paused_reason VARCHAR(40) NULL,
    invalid_count INT NOT NULL DEFAULT 0,
    created_utc DATETIME(6) NOT NULL,
    updated_utc DATETIME(6) NOT NULL,
    KEY ix_gift_code_players_created (created_utc)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE gift_code_redemptions (
    code_id BIGINT NOT NULL,
    governor_id VARCHAR(20) NOT NULL,
    status ENUM('queued','success','already','invalid_id','rejected','failed','manual') NOT NULL DEFAULT 'queued',
    attempts INT NOT NULL DEFAULT 0,
    next_attempt_utc DATETIME(6) NOT NULL,
    last_message VARCHAR(200) NULL,
    updated_utc DATETIME(6) NOT NULL,
    PRIMARY KEY (code_id, governor_id),
    KEY ix_gift_code_redemptions_due (status, next_attempt_utc),
    KEY ix_gift_code_redemptions_player (governor_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE gift_redeem_state (
    id TINYINT NOT NULL PRIMARY KEY,
    paused_until_utc DATETIME(6) NULL,
    pause_reason VARCHAR(40) NULL,
    last_sync_utc DATETIME(6) NULL,
    updated_utc DATETIME(6) NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

INSERT INTO gift_redeem_state (id, updated_utc) VALUES (1, UTC_TIMESTAMP(6));
