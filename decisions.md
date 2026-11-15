# Decisions

## 2026-11-15 · Test databases are pooled and reset, not copied fresh per test
- Decided by: Claude, default
- Why: measured on the owner's PC, copying the template's tables into a new database took as long as running the
  migrations (about 2.6 s both: the cost is creating InnoDB tables on Windows, not the migration SQL), and dropping took
  another 0.85 s. Resetting a used database (DELETE rows, put the seeded rows back, restore AUTO_INCREMENT) takes about
  70 ms. A database whose schema a test changed is dropped, not reused, so each test still starts from exactly the
  migrated schema.
- Rejected: CREATE TABLE ... LIKE copies (no faster, and LIKE leaves out foreign keys); mysqldump (an external tool,
  no faster); sharing one booted SiteFactory between tests (tests set their own config and services, so it would
  weaken isolation).
- Rests on: the measurements in PR "test: faster suite".

## 2026-11-15 · The template database is named kingshot_test_tmpl_<hash>
- Decided by: Claude, default
- Why: the test server's MySQL user is only granted kingshot_test_% databases. The hash covers every migration's name
  and text, so a branch with different migrations gets its own template and a stale one is never used.
  SiteFactory refuses to boot against a template.
- Rejected: a kingshot_tmpl_ prefix (access denied for the test user).
- Rests on: the test user's grants.

## 2026-11-15 · Leftover test databases are found by a lease, not dropped wholesale
- Decided by: Claude, default
- Why: test processes from other worktrees share the server, so "drop every kingshot_test_% at start" would break a
  run in progress. Each test process holds a MySQL named lock (GET_LOCK, named after the database) on every database it
  made, on one unpooled connection; the lock ends with the process however it ends. At start, a run drops every
  database of this kind whose lock is free. Older-style kingshot_test_<guid> databases (made by code still on other
  branches) have no lease, so they are dropped only when their tables are over 3 hours old, and an empty one is left
  (it may belong to a factory that has not booted yet). Templates are kept (small, and other branches use theirs).
- Rejected: dropping everything at start (breaks parallel runs); age alone for the new databases (pooled databases
  would sit around for hours, and a long run could lose its own).
- Rests on: several agents running tests on the same PC at once; MySQL 8 allowing many named locks per connection.

## 2026-11-15 · Copied tables are created with stopwords off
- Decided by: Claude, default
- Why: 0015_search_index creates its ngram full-text indexes with innodb_ft_enable_stopword = OFF. InnoDB fixes that
  setting into the index when the index is created, and SHOW CREATE TABLE does not show it, so a copy made with the
  default lost matches on names like "a" (SearchTests caught it). Copies use the same setting, and the template build
  stops with an error naming the file if a later migration creates a full-text index without it. A used full-text
  table is dropped and recreated on reset rather than emptied, because InnoDB keeps deleted rows in the index.
- Rejected: reading the setting back from INNODB_FT_CONFIG (needs a global variable and privileges the test user lacks).
- Rests on: 0015 being the only full-text migration today.
