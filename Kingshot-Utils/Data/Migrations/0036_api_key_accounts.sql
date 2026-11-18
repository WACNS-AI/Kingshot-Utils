CREATE TABLE IF NOT EXISTS api_key_accounts (
    id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    group_key VARCHAR(80) NOT NULL UNIQUE,
    name VARCHAR(80) NOT NULL UNIQUE,
    created_utc DATETIME(6) NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

INSERT IGNORE INTO api_key_accounts (group_key, name, created_utc)
SELECT DISTINCT account_group, account_group, UTC_TIMESTAMP(6) FROM api_keys;

INSERT IGNORE INTO api_key_accounts (group_key, name, created_utc)
VALUES ('default', 'default', UTC_TIMESTAMP(6));

ALTER TABLE api_keys
    ADD CONSTRAINT fk_api_keys_account_group
    FOREIGN KEY (account_group) REFERENCES api_key_accounts (group_key);
