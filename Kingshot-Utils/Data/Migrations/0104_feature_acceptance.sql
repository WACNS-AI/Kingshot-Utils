-- N1 switch-on ledger: when the owner last accepted a feature on a phone, once per language. A missing row means "not accepted yet".
-- A feature stays in the ledger when its row is removed (un-accept) or when the feature itself leaves the catalog (the row is simply never read).
CREATE TABLE feature_acceptance (
    feature_key VARCHAR(60) NOT NULL,
    language VARCHAR(8) NOT NULL,
    accepted_utc DATETIME(6) NOT NULL,
    PRIMARY KEY (feature_key, language)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
