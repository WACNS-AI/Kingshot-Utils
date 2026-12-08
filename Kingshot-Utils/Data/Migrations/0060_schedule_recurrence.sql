-- The schedule model (S2-4): an event type repeats by a recurrence with a time zone (every N days, weekly on chosen
-- weekdays, monthly), and an event remembers where it came from (the owner, a repeat rule, or the game's calendar through the
-- API-event mapping job of a later release) and its own reminder lead. Existing repeat rules convert to "every N days, UTC" so
-- they keep making the same starts. repeat_every_days / repeat_first_utc stay (and are still written) for one release, then a
-- later migration drops them.
ALTER TABLE events
    ADD COLUMN origin ENUM('owner','rule','api') NOT NULL DEFAULT 'owner' AFTER from_rule,
    ADD COLUMN api_name_key VARCHAR(160) NULL,
    ADD COLUMN api_kid INT NULL,
    ADD COLUMN reminder_minutes INT NULL,
    ADD KEY ix_events_api (api_kid, api_name_key, starts_utc);

UPDATE events SET origin = 'rule' WHERE from_rule = TRUE;

ALTER TABLE event_types
    ADD COLUMN recur_kind ENUM('none','every_n_days','weekly','monthly') NOT NULL DEFAULT 'none',
    ADD COLUMN recur_every INT NULL,
    ADD COLUMN recur_dow TINYINT UNSIGNED NULL,
    ADD COLUMN recur_dom TINYINT NULL,
    ADD COLUMN recur_local_time TIME NULL,
    ADD COLUMN recur_zone VARCHAR(64) NOT NULL DEFAULT 'UTC',
    ADD COLUMN recur_start DATE NULL,
    ADD COLUMN recur_end DATE NULL;

UPDATE event_types
SET recur_kind = 'every_n_days', recur_every = repeat_every_days,
    recur_local_time = TIME(repeat_first_utc), recur_start = DATE(repeat_first_utc)
WHERE repeat_every_days IS NOT NULL AND repeat_first_utc IS NOT NULL;
