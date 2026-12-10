-- Web push devices (S6-4). One row per browser a signed-in user turned alerts on in.
-- The endpoint is a bearer capability (anyone holding it can post to that browser), so it and the two keys are stored encrypted
-- (SecretPurposes.PushEndpoint); endpoint_hash is the SHA-256 of the endpoint for lookup and uniqueness, key_fingerprint says which
-- VAPID public key the subscription was made for (a regenerated key leaves older rows stale until the browser subscribes again).
-- A 404 or 410 from the push service deletes the row; other failures only count. Removing an account removes its devices.
CREATE TABLE push_subscription (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    user_id BIGINT NOT NULL,
    endpoint_hash CHAR(64) NOT NULL,
    endpoint_protected TEXT NOT NULL,
    p256dh_protected VARCHAR(600) NOT NULL,
    auth_protected VARCHAR(400) NOT NULL,
    key_fingerprint CHAR(16) NOT NULL,
    label VARCHAR(80) NULL,
    created_utc DATETIME(6) NOT NULL,
    last_ok_utc DATETIME(6) NULL,
    fail_count INT NOT NULL DEFAULT 0,
    UNIQUE KEY ux_push_endpoint (endpoint_hash),
    KEY ix_push_user (user_id),
    CONSTRAINT fk_push_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
