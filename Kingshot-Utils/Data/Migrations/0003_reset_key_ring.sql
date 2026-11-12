-- Keys written before the master key existed are plaintext; drop them so none survives (signs everyone out once).
DELETE FROM data_protection_keys;
