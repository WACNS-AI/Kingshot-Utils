-- K4a: how often each feature is opened, per week, by language and role. Counters only: no user id, no IP, no path, no
-- query string. `feature` is a PageCatalog row key (a closed set), `lang` a site language code and `role` one of
-- guest, user, manager, owner, so a row can never single out a person. week_start is the UTC Monday of the week.
-- Numbered 0105 (reserved for this PR; the other open PRs hold the numbers between 0088 and 0104).
CREATE TABLE feature_use (
    week_start DATE NOT NULL,
    feature VARCHAR(64) NOT NULL,
    lang VARCHAR(16) NOT NULL,
    role VARCHAR(16) NOT NULL,
    hits BIGINT UNSIGNED NOT NULL DEFAULT 0,
    PRIMARY KEY (week_start, feature, lang, role)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
