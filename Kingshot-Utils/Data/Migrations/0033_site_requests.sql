-- Every request the MightPulse website reader made (robots.txt, search, profile, alliance, KvK scores), plus the reads it
-- did not send (robots.txt said no, or its turn was too far off). Admin → Data → Website log. Kept for
-- SiteRequestLogRetentionDays; the response sample length is SiteRequestLogBodyChars.
CREATE TABLE site_requests (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    utc DATETIME(6) NOT NULL,
    source VARCHAR(20) NOT NULL,
    resource_key VARCHAR(760) CHARACTER SET utf8mb4 COLLATE utf8mb4_bin NOT NULL,
    step VARCHAR(20) NOT NULL,
    method VARCHAR(10) NOT NULL,
    url VARCHAR(2048) NOT NULL,
    user_agent VARCHAR(300) NOT NULL,
    outcome VARCHAR(40) NOT NULL,
    status_code SMALLINT NULL,
    reason VARCHAR(200) NULL,
    error VARCHAR(1000) NULL,
    wait_ms INT NOT NULL,
    duration_ms INT NOT NULL,
    response_bytes INT NULL,
    content_type VARCHAR(200) NULL,
    response_headers TEXT NULL,
    body_sample MEDIUMTEXT NULL,
    trace_id CHAR(32) NULL,
    KEY ix_site_requests_utc (utc),
    KEY ix_site_requests_outcome_utc (outcome, utc),
    KEY ix_site_requests_status_utc (status_code, utc),
    KEY ix_site_requests_trace (trace_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
