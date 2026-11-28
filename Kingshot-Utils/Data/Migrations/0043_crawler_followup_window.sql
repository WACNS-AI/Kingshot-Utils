ALTER TABLE crawl_queue
    ADD COLUMN followup_resource VARCHAR(768) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NULL,
    ADD COLUMN followup_until_utc DATETIME(6) NULL;
