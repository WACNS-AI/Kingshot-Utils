-- A signed-in user's saved language and time zone, so a new device picks them up. user_preference belongs to theming; this is
-- its own small table. The time zone is an IANA id detected once in the browser and editable on the account page.
-- Numbered 0057 (the Q1 plan said 0054; 0052-0054 were used by other work first, S1-1 has 0055 and S2-1 has 0056).
CREATE TABLE user_locale (
    user_id BIGINT NOT NULL PRIMARY KEY,
    culture VARCHAR(10) NULL,
    time_zone_id VARCHAR(64) NULL,
    updated_utc DATETIME(6) NOT NULL,
    CONSTRAINT fk_user_locale_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
