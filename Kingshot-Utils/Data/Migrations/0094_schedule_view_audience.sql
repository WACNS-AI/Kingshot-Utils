-- S7-a: the schedule page gets its own access key, schedule.view. Copy the audience of events.calendar into it so nothing opens by accident:
-- the page starts with the same audience the old calendar had. Only when no schedule.view row exists, so a re-run (or an owner's own choice) is never overwritten.
-- A missing events.calendar row means the catalog default (everyone), and schedule.view's own default is everyone too, so nothing is inserted then.
-- feature_access.updated_utc has no default, so it is supplied here.
INSERT INTO feature_access (feature_key, audience, updated_utc)
SELECT 'schedule.view', audience, UTC_TIMESTAMP(6)
FROM feature_access
WHERE feature_key = 'events.calendar'
  AND NOT EXISTS (SELECT 1 FROM feature_access WHERE feature_key = 'schedule.view');
