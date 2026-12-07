-- The catalog settings store (S2-1): one row per overridden key. A key with no row uses the default in code; "reset" deletes the row.
-- A Sensitive key holds {"enc": "<ciphertext>"} here, never the plain value.
CREATE TABLE app_settings (
    setting_key VARCHAR(80) NOT NULL PRIMARY KEY,
    value_json JSON NOT NULL,
    updated_utc DATETIME(6) NOT NULL,
    updated_by VARCHAR(60) NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
