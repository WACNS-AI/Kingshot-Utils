-- Tracked players who asked to be removed. Requests wait for the owner; an accepted request puts the governor ID (and
-- the uid known at that time) on the removal list, which every writer of player data checks before saving.
CREATE TABLE player_removal_requests (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    governor_id VARCHAR(20) NOT NULL,
    contact VARCHAR(200) NULL,
    reason VARCHAR(500) NOT NULL,
    ip VARCHAR(45) NULL,
    status ENUM('pending','accepted','rejected') NOT NULL DEFAULT 'pending',
    created_utc DATETIME(6) NOT NULL,
    decided_utc DATETIME(6) NULL,
    decided_by BIGINT NULL,
    KEY ix_removal_requests_status (status, created_utc),
    KEY ix_removal_requests_gid (governor_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE player_removals (
    governor_id VARCHAR(20) NOT NULL PRIMARY KEY,
    uid VARCHAR(20) NULL,
    removed_utc DATETIME(6) NOT NULL,
    request_id BIGINT NULL,
    KEY ix_player_removals_uid (uid)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
