-- The owner's "Needs you" queue (Admin -> Overview). A snoozed item stays hidden until until_utc passes or its count grows above
-- count_at_snooze. Rows are small and few (one per queue item key); expired ones are deleted when a new snooze is saved.
CREATE TABLE admin_queue_snoozes (
    item_key VARCHAR(80) NOT NULL PRIMARY KEY,
    until_utc DATETIME(6) NOT NULL,
    count_at_snooze INT NOT NULL,
    snoozed_by VARCHAR(60) NULL,
    created_utc DATETIME(6) NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- The redeem queue source reads one time window; without this it scans every redemption ever made.
CREATE INDEX ix_gift_code_redemptions_updated ON gift_code_redemptions (updated_utc, status);
