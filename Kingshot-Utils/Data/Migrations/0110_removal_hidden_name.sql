-- Intel fix: the alliance boards name each alliance's leader without a governor ID, so an opted-out leader can only be masked by name.
-- Accepting a removal deletes every stored copy of the player (search rows, snapshots), which leaves nothing to match the name against.
-- hidden_name keeps the one nickname needed to keep hiding that player on those boards; it is deleted with the removal row when the
-- holder undoes the opt-out. Nullable: removals made before this keep the old behaviour.
-- MigrationRunner applies this file step by step (the column only if missing), like 0058 and 0088: a factory reset keeps this table.
-- Numbered 0108: the highest on main was 0107 when this was written, intel's offset is +1 (given at merge, renumber if main moved).
ALTER TABLE player_removals ADD COLUMN hidden_name VARCHAR(100) NULL;
