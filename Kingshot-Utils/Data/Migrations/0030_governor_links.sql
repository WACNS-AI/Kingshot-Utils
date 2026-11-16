-- A signed-in account's own governor ("Your player"). Not verified: anyone can link any ID nobody else holds. One ID per
-- account and one account per ID; a second person who owns the ID claims it with proof (reviewed by the owner).
CREATE TABLE governor_links (
    user_id BIGINT NOT NULL PRIMARY KEY,
    governor_id VARCHAR(20) NOT NULL,
    linked_utc DATETIME(6) NOT NULL,
    UNIQUE KEY ux_governor_links_governor (governor_id),
    CONSTRAINT fk_governor_links_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
