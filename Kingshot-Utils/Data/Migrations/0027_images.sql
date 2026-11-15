-- Game images (player avatars, alliance flags, kingdom banners, hero icons) are kept here and served from /img/<hash>,
-- so visitors' browsers never load them from the data provider or the game's own servers. A row is added when a page
-- first links to an image (source_url only); the bytes are fetched on the first request for it and fetched again after
-- the owner's refresh period.
CREATE TABLE images (
    hash CHAR(40) NOT NULL PRIMARY KEY,
    source_url VARCHAR(1024) NOT NULL,
    content_type VARCHAR(100) NULL,
    bytes MEDIUMBLOB NULL,
    size_bytes INT NOT NULL DEFAULT 0,
    fetched_utc DATETIME(6) NULL,
    failed_utc DATETIME(6) NULL,
    created_utc DATETIME(6) NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
