CREATE TABLE advisor_accounts (
    user_id BIGINT NOT NULL PRIMARY KEY,
    account_json JSON NOT NULL,
    CONSTRAINT fk_advisor_accounts_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
