-- 0: never attempted, 1: attempted, 2: a due free follow-up after an upstream update.
ALTER TABLE crawl_queue
    ADD COLUMN queue_class TINYINT UNSIGNED NOT NULL DEFAULT 0,
    ADD COLUMN last_fetched_utc DATETIME(6) NULL,
    ADD KEY ix_crawl_queue_class_due (queue_class, due_utc),
    ADD KEY ix_crawl_queue_last_fetched_due (last_fetched_utc, due_utc);
