-- A per-source robots.txt exception the owner switches on: when robots_permission is on, the fetcher does not read
-- robots.txt for that one source (every other source still obeys it), and robots_permission_note records who granted
-- the permission and when. Off for every existing source.
ALTER TABLE gift_code_sources
    ADD COLUMN robots_permission BOOLEAN NOT NULL DEFAULT FALSE,
    ADD COLUMN robots_permission_note VARCHAR(300) NULL;

-- Who set a code's expiry, so a source's report never overrides a date the owner typed: 'owner' (the add form) or
-- 'source' (a source's listing); NULL while the code has no expiry. Every existing date counts as the owner's: before
-- this column the owner could re-add a source's code with a date of their own without changing its origin, so origin
-- does not tell who set the date. Only a code without a date, or a date a source sets from now on, is a source's.
ALTER TABLE gift_codes
    ADD COLUMN expiry_origin ENUM('owner','source') NULL;
UPDATE gift_codes SET expiry_origin = 'owner' WHERE expires_utc IS NOT NULL;

-- kingshot.net's JSON gift-code list. Its robots.txt disallows /api/, but the kingshot.net owner gave this site's owner
-- permission to use it, for this site only. Not trusted: its codes wait in the review queue until the owner trusts the
-- source in admin. Added only when no source already uses that address.
INSERT INTO gift_code_sources (name, url, kind, start_marker, end_marker, enabled, trusted, robots_permission, robots_permission_note, created_utc)
SELECT 'kingshot.net API', 'https://kingshot.net/api/gift-codes', 'kingshot-net-api', NULL, NULL, TRUE, FALSE, TRUE,
       'Permission granted by the kingshot.net owner to this site only (2026-12-08)', UTC_TIMESTAMP(6)
FROM DUAL
WHERE NOT EXISTS (SELECT 1 FROM gift_code_sources WHERE url LIKE 'https://kingshot.net/api/gift-codes%');
