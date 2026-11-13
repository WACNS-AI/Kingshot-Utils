-- How often each stored resource was viewed, per hour: drives how soon a viewed copy is refreshed (popular sooner).
CREATE TABLE resource_views (
    resource_key VARCHAR(760) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
    hour_utc DATETIME NOT NULL,
    views INT NOT NULL,
    PRIMARY KEY (resource_key, hour_utc),
    KEY ix_resource_views_hour (hour_utc)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
