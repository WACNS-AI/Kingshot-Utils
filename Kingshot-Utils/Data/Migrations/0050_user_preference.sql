CREATE TABLE user_preference (
    user_id BIGINT NOT NULL PRIMARY KEY,
    theme VARCHAR(16) NOT NULL,
    updated_utc DATETIME NOT NULL,
    CONSTRAINT fk_user_preference_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
