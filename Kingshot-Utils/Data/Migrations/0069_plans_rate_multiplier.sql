-- S1-6: the live-API and site-wide rate limits are multiplied by the account's plan (percent, 50..1000).
ALTER TABLE plans ADD COLUMN rate_multiplier_percent INT NOT NULL DEFAULT 100;
UPDATE plans SET rate_multiplier_percent = 200 WHERE plan_key = 'supporter';
