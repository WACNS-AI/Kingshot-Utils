-- Unified search (S3-c): a town-center level on stored players (the TC filter) and indexes for the filter-only searches.
-- A filter-only search is always scoped by a kingdom or an alliance tag, so (kid, power) serves "kingdom, by power" and
-- (alliance_tag, power) serves "tag, by power". No bare power index: nothing unscoped sorts by power, and search_players is
-- the most-written table. The old single-column kid key is covered by the new one and is dropped.
-- tc_level fills as stored copies are re-indexed; the owner presses "Rebuild search" once after the deploy to backfill it.
ALTER TABLE search_players
    ADD COLUMN tc_level INT NULL AFTER power,
    ADD KEY ix_search_players_kid_power (kid, power),
    ADD KEY ix_search_players_tag_power (alliance_tag, power),
    DROP KEY ix_search_players_kid;

-- The kingdom preview ranks a kingdom by counting the kingdoms of the same day with more power.
ALTER TABLE kingdom_snapshots
    ADD KEY ix_kingdom_snapshots_day_power (day, power);
