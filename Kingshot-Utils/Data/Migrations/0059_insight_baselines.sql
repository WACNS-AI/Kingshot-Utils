-- Insight engine (S2-3). insight_baselines holds, per kingdom, entity kind, metric, day and window, the median / p10 / p90 weekly
-- growth and (for players) the 101 quantiles of the latest values, written once a day by InsightBaselineJob from stored snapshots.
-- Entity kind 'kingdom' rows hold the median across all kingdoms (the same numbers on each kingdom's row).
CREATE TABLE insight_baselines (
    kid INT NOT NULL,
    entity_kind ENUM('player','alliance','kingdom') NOT NULL,
    metric VARCHAR(20) NOT NULL,
    day DATE NOT NULL,
    window_days INT NOT NULL,
    sample_count INT NOT NULL,
    growth_sample_count INT NULL,
    player_count BIGINT NULL,
    median_growth_pct DOUBLE NULL,
    p10_growth_pct DOUBLE NULL,
    p90_growth_pct DOUBLE NULL,
    value_quantiles JSON NULL,
    computed_utc DATETIME(6) NOT NULL,
    PRIMARY KEY (kid, entity_kind, metric, day, window_days),
    KEY ix_insight_baselines_day (day)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- Per-kingdom player samples (percentiles, medians) read by kid; before this only uid and day were indexed.
ALTER TABLE player_snapshots ADD KEY ix_player_snapshots_kid_day (kid, day);

-- The kingdom page needs composition and activity history.
ALTER TABLE kingdom_snapshots
    ADD COLUMN hero_power BIGINT NULL,
    ADD COLUMN troop_power BIGINT NULL,
    ADD COLUMN building_power BIGINT NULL,
    ADD COLUMN research_power BIGINT NULL,
    ADD COLUMN pet_power BIGINT NULL,
    ADD COLUMN master_power BIGINT NULL,
    ADD COLUMN active_players BIGINT NULL;
