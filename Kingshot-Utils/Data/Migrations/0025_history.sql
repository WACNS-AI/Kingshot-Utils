-- History: one row per player, alliance and kingdom per data day (the UTC day the data was current, not the day it was
-- fetched), recorded from every stored MightPulse copy and topped up once a day by the snapshot job. Players are keyed
-- by uid and alliances by aid, never by name or tag. A roster counts as a membership set only when it was complete
-- (alliance_roster_complete), so a short roster page never reports anyone as "left". The watchlist is the owner's list
-- of extra players and alliances the job keeps snapshotting. All tables of the feature live in this one migration.
CREATE TABLE player_snapshots (
    uid BIGINT NOT NULL,
    day DATE NOT NULL,
    governor_id BIGINT NULL,
    nick_name VARCHAR(100) NULL,
    kid INT NULL,
    alliance_aid BIGINT NULL,
    alliance_tag VARCHAR(20) COLLATE utf8mb4_bin NULL,
    power BIGINT NULL,
    kills BIGINT NULL,
    tc_level INT NULL,
    data_utc DATETIME(6) NOT NULL,
    PRIMARY KEY (uid, day),
    KEY ix_player_snapshots_alliance (alliance_aid, day),
    KEY ix_player_snapshots_gid (governor_id),
    KEY ix_player_snapshots_day (day)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE alliance_snapshots (
    aid BIGINT NOT NULL,
    day DATE NOT NULL,
    kid INT NOT NULL,
    tag VARCHAR(20) COLLATE utf8mb4_bin NOT NULL,
    name VARCHAR(100) NULL,
    power BIGINT NULL,
    member_count INT NULL,
    data_utc DATETIME(6) NOT NULL,
    PRIMARY KEY (aid, day),
    KEY ix_alliance_snapshots_tag (kid, tag, day),
    KEY ix_alliance_snapshots_day (day)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE alliance_roster_days (
    aid BIGINT NOT NULL,
    day DATE NOT NULL,
    uid BIGINT NOT NULL,
    PRIMARY KEY (aid, day, uid),
    KEY ix_alliance_roster_days_uid (uid)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE alliance_roster_complete (
    aid BIGINT NOT NULL,
    day DATE NOT NULL,
    data_utc DATETIME(6) NOT NULL,
    PRIMARY KEY (aid, day)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE kingdom_snapshots (
    kid INT NOT NULL,
    day DATE NOT NULL,
    power BIGINT NULL,
    player_count BIGINT NULL,
    alliance_count BIGINT NULL,
    data_utc DATETIME(6) NOT NULL,
    PRIMARY KEY (kid, day)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE watchlist (
    id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    kind VARCHAR(10) NOT NULL,
    kid INT NULL,
    governor_id BIGINT NULL,
    tag VARCHAR(20) COLLATE utf8mb4_bin NULL,
    uid BIGINT NULL,
    aid BIGINT NULL,
    added_by_user_id BIGINT NULL,
    added_utc DATETIME(6) NOT NULL,
    UNIQUE KEY ux_watchlist_player (kind, governor_id),
    UNIQUE KEY ux_watchlist_alliance (kind, kid, tag)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
