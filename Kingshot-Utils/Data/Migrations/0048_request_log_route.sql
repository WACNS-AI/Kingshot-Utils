-- The route template a request matched (for example players/{id}), so the Traffic page can time routes rather than
-- raw paths. Rows from before this migration, and requests that matched no route, stay NULL and are left out of the
-- route report. No index: the report reads one time window through the existing utc key, as the summaries do.
-- INSTANT: the column is added without copying the table, so the migration does not hold start-up.
ALTER TABLE request_log ADD COLUMN route VARCHAR(200) NULL, ALGORITHM=INSTANT;
