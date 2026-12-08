-- One row per rename check an account took (S8-d), so the hourly check limit counts the checks inside the window rather than an
-- attempt's lifetime total whenever its last check is recent. Rows go with their attempt.
CREATE TABLE verification_checks (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    user_id BIGINT NOT NULL,
    attempt_id BIGINT NOT NULL,
    checked_utc DATETIME(6) NOT NULL,
    KEY ix_vc_user (user_id, checked_utc),
    CONSTRAINT fk_vc_attempt FOREIGN KEY (attempt_id) REFERENCES verification_attempts (id) ON DELETE CASCADE,
    CONSTRAINT fk_vc_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
