-- Stage 1 general feedback: a short note a signed-in member sends from the footer "Feedback" link, kept for the owner (admin page
-- /admin/feedback). The only link to a person is the account (user_id): deleted with the account (cascade) and listed on the privacy
-- page. `page` is the key of a catalog page the note was written from (a closed set, never a path with ids or a query string), `lang`
-- the site language the member used. No IP, no user agent. `handled_utc` is the owner's "done" mark. Old notes are deleted by the daily
-- purge (feedback.notes.keep_days).
-- Numbered 0109 (reserved for this PR together with 0108).
CREATE TABLE user_feedback (
    id           BIGINT       NOT NULL AUTO_INCREMENT PRIMARY KEY,
    user_id      BIGINT       NOT NULL,
    created_utc  DATETIME(6)  NOT NULL,
    lang         VARCHAR(16)  NOT NULL,
    page         VARCHAR(64)  NULL,
    message      TEXT         NOT NULL,
    handled_utc  DATETIME(6)  NULL,
    CONSTRAINT fk_user_feedback_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE,
    INDEX ix_user_feedback_created (created_utc),
    INDEX ix_user_feedback_user (user_id, created_utc)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
