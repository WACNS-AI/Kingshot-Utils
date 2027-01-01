-- Transfers feed (kingdom feeds spec §4): who moved between kingdoms in each transfer, kept so the pages read the site's own copy.
-- transfer_windows and transfer_groups are game data (the transfers and their kingdom ranges); transfer_moves holds one row per month
-- and player (listed on the privacy page, deleted on an opt-out); transfer_loads remembers the kingdoms read on page view, and with
-- what result, so the next view does not ask again.
CREATE TABLE IF NOT EXISTS transfer_windows (
    month      CHAR(7)      NOT NULL PRIMARY KEY,
    name       VARCHAR(60)  NULL,
    starts_utc DATETIME(6)  NULL,
    ends_utc   DATETIME(6)  NULL,
    live       TINYINT(1)   NOT NULL,
    seen_utc   DATETIME(6)  NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE IF NOT EXISTS transfer_groups (
    month              CHAR(7)     NOT NULL,
    group_no           INT         NOT NULL,
    first_kid          INT         NOT NULL,
    last_kid           INT         NOT NULL,
    read_utc           DATETIME(6) NULL,
    source_updated_utc DATETIME(6) NULL,
    moves              INT         NOT NULL DEFAULT 0,
    PRIMARY KEY (month, group_no)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE IF NOT EXISTS transfer_moves (
    month        CHAR(7)      NOT NULL,
    uid          BIGINT       NOT NULL,
    governor_id  BIGINT       NOT NULL,
    nick_name    VARCHAR(100) NULL,
    alliance_tag VARCHAR(20)  NULL,
    power        BIGINT       NULL,
    town_center  SMALLINT     NULL,
    from_kid     INT          NOT NULL,
    to_kid       INT          NOT NULL,
    seen_utc     DATETIME(6)  NULL,
    PRIMARY KEY (month, uid),
    INDEX ix_transfer_moves_to (month, to_kid, power, governor_id),
    INDEX ix_transfer_moves_from (month, from_kid, power, governor_id),
    INDEX ix_transfer_moves_governor (governor_id),
    INDEX ix_transfer_moves_uid (uid)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE IF NOT EXISTS transfer_loads (
    month              CHAR(7)     NOT NULL,
    kid                INT         NOT NULL,
    read_utc           DATETIME(6) NULL,     -- the last good answer
    outcome            VARCHAR(12) NOT NULL, -- of the last attempt
    source_updated_utc DATETIME(6) NULL,
    tried_utc          DATETIME(6) NOT NULL, -- the last attempt
    PRIMARY KEY (month, kid)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
