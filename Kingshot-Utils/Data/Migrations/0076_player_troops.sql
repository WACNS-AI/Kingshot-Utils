-- Troop tiers (S4-c): the latest tier and Truegold level per troop type of a player, from the "troops" block of a stored player copy
-- (include=troops). Latest values only (no history); newer data wins. Never holds troop counts. Deleted when the player opts out.
-- best_tier is the highest tier of the three types and is what the roster filter and sort will read.
CREATE TABLE player_troops (
    uid BIGINT NOT NULL PRIMARY KEY,
    data_utc DATETIME(6) NOT NULL,
    infantry_tier TINYINT UNSIGNED NULL, infantry_tg TINYINT UNSIGNED NULL,
    cavalry_tier TINYINT UNSIGNED NULL,  cavalry_tg TINYINT UNSIGNED NULL,
    archer_tier TINYINT UNSIGNED NULL,   archer_tg TINYINT UNSIGNED NULL,
    best_tier TINYINT UNSIGNED NULL,
    KEY ix_player_troops_alliance_tier (best_tier)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
