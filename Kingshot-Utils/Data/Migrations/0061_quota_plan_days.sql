-- The quota planner's daily record (S2-6): per consumer and UTC day, what the plan said the feature would cost
-- and what api_calls shows it did. observed_* are NULL until the day has been read back. Kept for quota.plan_keep_days.
CREATE TABLE quota_plan_days (
    day DATE NOT NULL,
    consumer_key VARCHAR(60) NOT NULL,
    planned_calls DOUBLE NOT NULL,
    observed_calls INT NULL,
    observed_charged INT NULL,
    PRIMARY KEY (day, consumer_key)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
