-- Claims on a governor ID another account has linked. The claimant uploads a screenshot of their own in-game Governor
-- Profile and sends the claim's code in an in-game mail to the owner's governor; the owner matches both and approves
-- (the ID moves to the claimant) or rejects. The current holder keeps the ID while a claim is open. Screenshots are
-- deleted a set number of days after the decision (Admin -> Claims).
CREATE TABLE governor_claims (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    governor_id VARCHAR(20) NOT NULL,
    claimant_user_id BIGINT NOT NULL,
    holder_user_id BIGINT NULL,
    code CHAR(6) NOT NULL,
    note VARCHAR(300) NULL,
    screenshot MEDIUMBLOB NULL,
    screenshot_type VARCHAR(20) NOT NULL,
    status ENUM('open','approved','rejected','withdrawn') NOT NULL DEFAULT 'open',
    decision_note VARCHAR(300) NULL,
    created_utc DATETIME(6) NOT NULL,
    decided_utc DATETIME(6) NULL,
    KEY ix_governor_claims_status (status, created_utc),
    KEY ix_governor_claims_claimant (claimant_user_id, status),
    KEY ix_governor_claims_holder (holder_user_id, status),
    CONSTRAINT fk_governor_claims_claimant FOREIGN KEY (claimant_user_id) REFERENCES users (id) ON DELETE CASCADE,
    CONSTRAINT fk_governor_claims_holder FOREIGN KEY (holder_user_id) REFERENCES users (id) ON DELETE SET NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
