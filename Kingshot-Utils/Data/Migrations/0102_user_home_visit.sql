-- Home "since your last visit" marker (S9-d, spec S9 section 5.1). One row per signed-in account: the latest Home view, and the last view of the
-- visit before the current one. Personal data (when you opened Home): deleted with the account (cascade) and clearable on the privacy page.
-- Not `users.last_seen_utc`: that is touched on every signed-in request, so it always reads "now" and cannot mark the previous visit.
CREATE TABLE user_home_visit (
    user_id      BIGINT      NOT NULL PRIMARY KEY,
    last_utc     DATETIME(6) NOT NULL,   -- the latest Home view
    previous_utc DATETIME(6) NULL,       -- the last view of the visit before the current one
    CONSTRAINT fk_user_home_visit_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
