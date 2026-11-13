-- Name search over every player and alliance the site has stored. ngram full-text indexes find any part of a name in
-- any script (Arabic, CJK, Latin). The stopword list is turned off while the indexes are created: with ngram it would
-- drop every two-letter piece containing a stopword such as "a", so names with that letter would never match.
SET SESSION innodb_ft_enable_stopword = OFF;

CREATE TABLE search_players (
    governor_id BIGINT NOT NULL PRIMARY KEY,
    uid BIGINT NULL,
    nick_name VARCHAR(100) NOT NULL,
    kid INT NULL,
    alliance_tag VARCHAR(20) NULL,
    power BIGINT NULL,
    updated_utc DATETIME(6) NOT NULL,
    KEY ix_search_players_name (nick_name),
    KEY ix_search_players_uid (uid),
    KEY ix_search_players_kid (kid),
    FULLTEXT KEY ft_search_players_name (nick_name) WITH PARSER ngram
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE search_alliances (
    kid INT NOT NULL,
    tag VARCHAR(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
    aid BIGINT NULL,
    name VARCHAR(100) NULL,
    power BIGINT NULL,
    member_count INT NULL,
    updated_utc DATETIME(6) NOT NULL,
    PRIMARY KEY (kid, tag),
    KEY ix_search_alliances_name (name),
    FULLTEXT KEY ft_search_alliances_name (name) WITH PARSER ngram
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

SET SESSION innodb_ft_enable_stopword = ON;
