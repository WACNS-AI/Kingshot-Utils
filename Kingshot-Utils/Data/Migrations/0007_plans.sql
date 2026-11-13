CREATE TABLE plans (
    id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    plan_key VARCHAR(30) NOT NULL,
    name VARCHAR(60) NOT NULL,
    display_price VARCHAR(40) NULL,
    refresh_min_age_minutes INT NOT NULL,
    refreshes_per_hour INT NOT NULL,
    plan_rank INT NOT NULL,
    is_default BOOL NOT NULL DEFAULT 0,
    enabled BOOL NOT NULL DEFAULT 1,
    UNIQUE KEY ux_plans_key (plan_key)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

INSERT INTO plans (plan_key, name, display_price, refresh_min_age_minutes, refreshes_per_hour, plan_rank, is_default, enabled) VALUES
    ('free', 'Free', NULL, 30, 20, 0, 1, 1),
    ('supporter', 'Supporter', '$2 / month', 5, 100, 10, 0, 1);

CREATE TABLE user_plans (
    user_id BIGINT NOT NULL PRIMARY KEY,
    plan_id INT NOT NULL,
    starts_utc DATETIME(6) NOT NULL,
    ends_utc DATETIME(6) NULL,
    assigned_by BIGINT NULL,
    note VARCHAR(200) NULL,
    CONSTRAINT fk_user_plans_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE,
    CONSTRAINT fk_user_plans_plan FOREIGN KEY (plan_id) REFERENCES plans (id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
