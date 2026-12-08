-- Faster verification (S8-d): a player renames the governor to include a short code and the site reads the name from game data.
-- One row per code a player asked for (verification_attempts); the screenshot path (S8-g) keeps the pictures a human must look at
-- in verification_images until delete_after_utc. No text read from a picture is ever stored; flags_json holds booleans and numbers only.
CREATE TABLE verification_attempts (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    user_id BIGINT NOT NULL,
    governor_id VARCHAR(20) NOT NULL,
    method VARCHAR(20) NOT NULL,          -- rename-code | screenshot
    code VARCHAR(12) NOT NULL,
    status VARCHAR(16) NOT NULL,          -- open | passed | failed | review | expired | cancelled
    claim_id BIGINT NULL,
    checks INT NOT NULL DEFAULT 0,
    last_check_utc DATETIME(6) NULL,
    last_result VARCHAR(24) NULL,         -- name-missing | not-fresh | api-down | not-found | id-mismatch | code-missing | unreadable
    flags_json JSON NULL,                 -- booleans and numbers only: idFound, codeFound, nameScore, imageCount
    created_utc DATETIME(6) NOT NULL,
    expires_utc DATETIME(6) NOT NULL,
    decided_utc DATETIME(6) NULL,
    decided_by VARCHAR(60) NULL,
    KEY ix_va_user (user_id, status),
    KEY ix_va_status (status, expires_utc),
    KEY ix_va_gov (governor_id),
    CONSTRAINT fk_va_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE verification_images (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    attempt_id BIGINT NOT NULL,
    ord TINYINT NOT NULL,
    content_type VARCHAR(20) NOT NULL,
    bytes MEDIUMBLOB NOT NULL,
    created_utc DATETIME(6) NOT NULL,
    delete_after_utc DATETIME(6) NOT NULL,
    KEY ix_vi_delete (delete_after_utc),
    CONSTRAINT fk_vi_attempt FOREIGN KEY (attempt_id) REFERENCES verification_attempts (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- A claim can now be proven by a rename (no screenshot): how it was proven, the attempt behind it, and what the automatic check said.
ALTER TABLE governor_claims
    ADD COLUMN method VARCHAR(20) NOT NULL DEFAULT 'screenshot',   -- screenshot | rename-code
    ADD COLUMN attempt_id BIGINT NULL,
    ADD COLUMN auto_result VARCHAR(40) NULL;
