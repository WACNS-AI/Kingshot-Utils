-- Intel snapshot columns (S4-a). recorded_utc is the server's WRITE time of a row (data_utc is when the data was current), so the
-- change detector's watermark never skips a copy that was stored late with older data. MySQL bumps it only when a column value really changes.
-- Existing rows all get the migration time, so the first detector runs walk the whole stored history and back-fill the change feed.
-- player_snapshots is the largest table: the columns and the index are added online.
-- The composition columns and active_players of kingdom_snapshots come from 0059 (S2-3): not repeated here.
ALTER TABLE player_snapshots
    ADD COLUMN alliance_rank TINYINT NULL AFTER alliance_tag,
    ADD COLUMN loc_hash INT UNSIGNED NULL AFTER tc_level,
    ADD COLUMN recorded_utc DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
    ADD KEY ix_player_snapshots_recorded (recorded_utc, uid, day),
    ALGORITHM=INPLACE, LOCK=NONE;

ALTER TABLE alliance_snapshots
    ADD COLUMN recorded_utc DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
    ADD KEY ix_alliance_snapshots_recorded (recorded_utc, aid, day);

ALTER TABLE alliance_roster_complete
    ADD COLUMN recorded_utc DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6),
    ADD KEY ix_alliance_roster_complete_recorded (recorded_utc, aid, day);

-- Kingdom list fields (the kingdoms:{page}:{size} copy and the kingdom copy carry them); a missing field stays NULL and the UI hides it.
ALTER TABLE kingdom_snapshots
    ADD COLUMN name VARCHAR(100) NULL,
    ADD COLUMN age_days INT NULL,
    ADD COLUMN active_7d BIGINT NULL,
    ADD COLUMN active_30d BIGINT NULL,
    ADD COLUMN power_gain_7d BIGINT NULL,
    ADD COLUMN tc_pushers_7d BIGINT NULL,
    ADD COLUMN power_rank INT NULL,
    ADD COLUMN recorded_utc DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6) ON UPDATE CURRENT_TIMESTAMP(6);
