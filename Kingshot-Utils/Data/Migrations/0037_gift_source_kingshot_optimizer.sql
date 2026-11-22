-- Kingshot Optimizer's gift-code page as a source (checked on 2026-11-22: answers 200 to a plain request, no challenge
-- page, and robots.txt allows every crawler except named AI ones). Not trusted: its codes wait in the review queue
-- until the owner trusts the source in admin. Added only when no source already uses that address.
INSERT INTO gift_code_sources (name, url, kind, start_marker, end_marker, enabled, trusted, created_utc)
SELECT 'Kingshot Optimizer', 'https://kingshotoptimizer.com/gift-codes/', 'kingshot-optimizer', NULL, NULL, TRUE, FALSE, UTC_TIMESTAMP(6)
FROM DUAL
WHERE NOT EXISTS (SELECT 1 FROM gift_code_sources WHERE url LIKE 'https://kingshotoptimizer.com/gift-codes%');
