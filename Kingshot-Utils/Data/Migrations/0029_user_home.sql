-- A signed-in player's own home kingdom (and optional alliance tag). NULL: the player follows the site's home.
ALTER TABLE users
    ADD COLUMN home_kingdom_id INT NULL,
    ADD COLUMN home_alliance_tag VARCHAR(10) NULL;
