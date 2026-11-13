CREATE TABLE feature_access (
    feature_key VARCHAR(60) NOT NULL PRIMARY KEY,
    -- everyone, signed-in, plan:<key>, owner or off. A missing row means the catalog default.
    audience VARCHAR(40) NOT NULL,
    updated_utc DATETIME(6) NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
