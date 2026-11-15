-- Whether each MightPulse key is on the paid "Mighty" plan, as GET /v1/usage reports it ("mighty": true/false). NULL
-- until the key is checked. A free key refused a Mighty-only endpoint (403 mighty_required) is also recorded as free.
ALTER TABLE api_keys
    ADD COLUMN mighty TINYINT(1) NULL,
    ADD COLUMN tier_checked_utc DATETIME(6) NULL;
