-- S7-e: a full event keeps a waitlist. A sign-up is 'in' (counts toward the cap, shows in lineups) or 'waitlist' (waits for a place).
-- Planned 0081 in the Q1 plan; numbered 0084 because 0080 to 0083 went to other Q1 work first.
-- Every entry made before this stays 'in'. Per event type: whether the waitlist is on and how long it may grow (0 = no limit).
ALTER TABLE event_signups
    ADD COLUMN state ENUM('in','waitlist') NOT NULL DEFAULT 'in' AFTER source,
    ADD COLUMN waitlisted_utc DATETIME(6) NULL,
    ADD COLUMN promoted_utc DATETIME(6) NULL,
    ADD KEY ix_event_signups_wait (event_id, state, waitlisted_utc, id);
ALTER TABLE event_types
    ADD COLUMN waitlist_enabled BOOLEAN NOT NULL DEFAULT TRUE,
    ADD COLUMN waitlist_max INT NOT NULL DEFAULT 20;
