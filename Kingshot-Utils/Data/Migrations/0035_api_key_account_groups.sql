ALTER TABLE api_keys
    ADD COLUMN account_group VARCHAR(80) NOT NULL DEFAULT 'default';
