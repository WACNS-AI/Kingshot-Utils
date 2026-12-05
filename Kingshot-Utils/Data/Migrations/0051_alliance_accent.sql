-- The colour an alliance's pages wear: a hue (0-359) the owner picks; lightness and chroma come from the visitor's theme.
-- tag has the width and (case-sensitive) collation of search_alliances.tag.
CREATE TABLE alliance_accent (
    kingdom_id INT NOT NULL,
    tag VARCHAR(20) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
    hue SMALLINT NOT NULL,
    updated_utc DATETIME NOT NULL,
    PRIMARY KEY (kingdom_id, tag)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
