-- The KvK pairings for the current season, one row per kingdom, replaced whole whenever the upstream document changes.
-- Pages are cut in SQL (see KvkMatchupIndex), so the table is indexed by kingdom and by opponent.
CREATE TABLE kvk_matchups (
    kid INT NOT NULL PRIMARY KEY,
    name VARCHAR(120) NULL,
    opponent_kid INT NULL,
    opponent_name VARCHAR(120) NULL,
    season INT NULL,
    stage VARCHAR(40) NULL,
    data_time DATETIME(6) NOT NULL,
    KEY ix_kvk_matchups_opponent (opponent_kid)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
