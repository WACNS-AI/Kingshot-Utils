-- "View as user": one row per owner view of an account. The row is the server-side half of the signed ticket cookie: the
-- ticket only works while its row is open (ended_utc NULL) and unexpired, so Stop, sign-out and expiry revoke it for good.
-- owner_user_id is NULL for the break-glass owner (Admin cookie, no account).
CREATE TABLE view_as_sessions (
    id CHAR(32) NOT NULL PRIMARY KEY,
    owner_user_id BIGINT NULL,
    target_user_id BIGINT NOT NULL,
    mode VARCHAR(10) NOT NULL,
    started_utc DATETIME(6) NOT NULL,
    expires_utc DATETIME(6) NOT NULL,
    ended_utc DATETIME(6) NULL,
    end_reason VARCHAR(40) NULL,
    KEY ix_view_as_sessions_started (started_utc),
    KEY ix_view_as_sessions_owner_open (owner_user_id, ended_utc),
    CONSTRAINT fk_view_as_sessions_target FOREIGN KEY (target_user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- When the owner last started a view of this account (the account page's "the site owner viewed your account" notice).
-- INSTANT: no table copy, so the migration does not hold start-up.
ALTER TABLE users ADD COLUMN viewed_by_owner_utc DATETIME(6) NULL, ALGORITHM=INSTANT;
