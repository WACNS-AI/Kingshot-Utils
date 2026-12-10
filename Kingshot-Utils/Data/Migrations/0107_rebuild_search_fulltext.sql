-- A data reset (TRUNCATE) recreates a table's full-text index with the session's stopword setting. On a default session
-- that is ON, and the ngram index then drops every two-letter piece containing a stopword such as "a", so names like
-- "Big Ali" stop matching "ali". Rebuild both indexes here with stopwords OFF. Each ALTER drops and re-adds its index in
-- one statement, so a failed run leaves the old index in place and can simply run again.
SET SESSION innodb_ft_enable_stopword = OFF;

ALTER TABLE search_players
    DROP INDEX ft_search_players_name,
    ADD FULLTEXT KEY ft_search_players_name (nick_name) WITH PARSER ngram;

ALTER TABLE search_alliances
    DROP INDEX ft_search_alliances_name,
    ADD FULLTEXT KEY ft_search_alliances_name (name) WITH PARSER ngram;

SET SESSION innodb_ft_enable_stopword = ON;
