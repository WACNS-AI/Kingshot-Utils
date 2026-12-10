-- My targets (S4-h, spec S4 section 5.4). A signed-in member's own list of players, alliances and kingdoms to follow, with a note and
-- a group each. Personal data: deleted with the account (cascade). The site-wide `watchlist` table is untouched and stays the
-- owner's Featured list. `target_alerts` is created here with its parent because the foreign key needs both in one migration order;
-- the rows are written by S4-k (target alerts) and pruned after `targets.alerts_keep_days`.
CREATE TABLE user_target_groups (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    user_id BIGINT NOT NULL,
    name VARCHAR(40) NOT NULL,
    sort_order INT NOT NULL DEFAULT 0,
    UNIQUE KEY ux_utg_user_name (user_id, name),
    CONSTRAINT fk_utg_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE user_targets (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    user_id BIGINT NOT NULL,
    kind ENUM('player','alliance','kingdom') NOT NULL,
    target_key VARCHAR(40) COLLATE utf8mb4_bin NOT NULL,   -- governor id | "kid/TAG" | kid; binary because alliance tags are case-sensitive
    governor_id VARCHAR(20) NULL, uid BIGINT NULL,   -- governor ids are strings, as in governor_links
    kid INT NULL, tag VARCHAR(20) COLLATE utf8mb4_bin NULL, aid BIGINT NULL,
    group_id BIGINT NULL,
    note VARCHAR(300) NULL,
    alert_enabled TINYINT(1) NOT NULL DEFAULT 1,
    alert_pct DECIMAL(5,2) NULL,              -- null = the site default
    alert_mask INT NOT NULL DEFAULT 0,        -- bit set of alert kinds; 0 = all kinds
    created_utc DATETIME(6) NOT NULL,
    updated_utc DATETIME(6) NOT NULL,
    UNIQUE KEY ux_user_targets (user_id, kind, target_key),
    KEY ix_user_targets_kind (kind, target_key),
    KEY ix_user_targets_uid (uid),
    KEY ix_user_targets_aid (aid),
    KEY ix_user_targets_kid (kind, kid),
    KEY ix_user_targets_group (user_id, group_id),
    CONSTRAINT fk_user_targets_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE,
    CONSTRAINT fk_user_targets_group FOREIGN KEY (group_id) REFERENCES user_target_groups (id) ON DELETE SET NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE target_alerts (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    user_id BIGINT NOT NULL,
    target_id BIGINT NOT NULL,
    event_id BIGINT NULL,                     -- the change_events row; NULL for a kingdom power move (no event row)
    kingdom_day DATE NULL, pct DECIMAL(7,2) NULL, delta BIGINT NULL,   -- set only for a kingdom power move
    created_utc DATETIME(6) NOT NULL,
    read_utc DATETIME(6) NULL,
    UNIQUE KEY ux_target_alerts (target_id, event_id),
    UNIQUE KEY ux_target_alerts_kday (target_id, kingdom_day),   -- one kingdom move per target per day (NULLs do not clash)
    KEY ix_target_alerts_user (user_id, read_utc, id),
    CONSTRAINT fk_target_alerts_target FOREIGN KEY (target_id) REFERENCES user_targets (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
