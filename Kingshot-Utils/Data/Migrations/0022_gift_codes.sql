-- Gift codes. Sources are public pages the owner manages; each names the parser that reads it. Codes found by an
-- untrusted source wait in a review queue; trusted sources and codes the owner adds publish at once. Every check is
-- logged in gift_code_runs. The code column uses the case-insensitive collation, so VIP777 and vip777 are one code.
CREATE TABLE gift_code_sources (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    name VARCHAR(80) NOT NULL,
    url VARCHAR(500) NOT NULL,
    kind VARCHAR(40) NOT NULL,
    start_marker VARCHAR(120) NULL,
    end_marker VARCHAR(120) NULL,
    enabled BOOLEAN NOT NULL DEFAULT TRUE,
    trusted BOOLEAN NOT NULL DEFAULT FALSE,
    state ENUM('new','ok','failed','unavailable') NOT NULL DEFAULT 'new',
    last_checked_utc DATETIME(6) NULL,
    last_ok_utc DATETIME(6) NULL,
    last_error VARCHAR(300) NULL,
    last_found INT NULL,
    created_utc DATETIME(6) NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- Defaults checked on 2026-11-15: each answers 200 to a plain request, has no challenge page, and robots.txt allows it.
-- kingshot.net's JSON API is not used: its robots.txt disallows /api/.
INSERT INTO gift_code_sources (name, url, kind, start_marker, end_marker, enabled, trusted, created_utc) VALUES
    ('Kingshot.net', 'https://kingshot.net/gift-codes', 'kingshot-net', NULL, NULL, TRUE, TRUE, UTC_TIMESTAMP(6)),
    ('Pocket Gamer', 'https://www.pocketgamer.com/kingshot/codes/', 'section-list', 'Active Kingshot codes', 'Expired codes', TRUE, FALSE, UTC_TIMESTAMP(6)),
    ('Beebom', 'https://beebom.com/kingshot-codes/', 'section-list', 'All New Kingshot Codes', 'Expired Kingshot Codes', TRUE, FALSE, UTC_TIMESTAMP(6));

CREATE TABLE gift_codes (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    code VARCHAR(40) NOT NULL,
    status ENUM('pending','active','ended','rejected','expired') NOT NULL,
    expires_utc DATETIME(6) NULL,
    first_seen_utc DATETIME(6) NOT NULL,
    published_utc DATETIME(6) NULL,
    ended_utc DATETIME(6) NULL,
    origin ENUM('owner','source') NOT NULL,
    source_id BIGINT NULL,
    found_by VARCHAR(400) NULL,
    UNIQUE KEY ux_gift_codes_code (code),
    KEY ix_gift_codes_status (status, published_utc)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE gift_code_runs (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    trigger_kind ENUM('schedule','manual') NOT NULL,
    started_utc DATETIME(6) NOT NULL,
    finished_utc DATETIME(6) NULL,
    sources_checked INT NOT NULL DEFAULT 0,
    sources_failed INT NOT NULL DEFAULT 0,
    sources_skipped INT NOT NULL DEFAULT 0,
    new_codes INT NOT NULL DEFAULT 0,
    duplicate_codes INT NOT NULL DEFAULT 0,
    expired_codes INT NOT NULL DEFAULT 0,
    details JSON NULL,
    KEY ix_gift_code_runs_started (started_utc)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
