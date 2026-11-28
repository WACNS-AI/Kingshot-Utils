ALTER TABLE gift_code_redemptions
    ADD COLUMN processing_token CHAR(32) NULL,
    ADD COLUMN processing_until_utc DATETIME(6) NULL;
