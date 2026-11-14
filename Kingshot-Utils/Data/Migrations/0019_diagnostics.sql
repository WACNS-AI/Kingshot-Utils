-- Diagnostics: unhandled errors and warnings/errors from the app's own logging, all keyed by the W3C trace id the
-- error page shows as its reference; request and audit rows carry the same id so one trace joins them.
CREATE TABLE error_log (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    utc DATETIME(6) NOT NULL,
    trace_id CHAR(32) NOT NULL,
    source VARCHAR(200) NOT NULL,
    method VARCHAR(10) NULL,
    path VARCHAR(500) NULL,
    query VARCHAR(1000) NULL,
    user_id BIGINT NULL,
    ip VARCHAR(45) NULL,
    exception_type VARCHAR(200) NOT NULL,
    message VARCHAR(2000) NOT NULL,
    detail TEXT NOT NULL,
    KEY ix_error_log_utc (utc),
    KEY ix_error_log_trace (trace_id),
    KEY ix_error_log_type_utc (exception_type, utc)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE app_log (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    utc DATETIME(6) NOT NULL,
    level VARCHAR(12) NOT NULL,
    category VARCHAR(200) NOT NULL,
    event_id INT NULL,
    message VARCHAR(2000) NOT NULL,
    exception TEXT NULL,
    trace_id CHAR(32) NULL,
    span_id CHAR(16) NULL,
    KEY ix_app_log_utc (utc),
    KEY ix_app_log_trace (trace_id),
    KEY ix_app_log_level_utc (level, utc)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- Column and index in separate statements: ADD COLUMN alone is instant in MySQL 8, and ADD KEY alone builds in place,
-- so the request log (up to 30 days of traffic) is not rebuilt while the site waits for migrations at startup.
ALTER TABLE request_log ADD COLUMN trace_id CHAR(32) NULL, ALGORITHM=INSTANT;
ALTER TABLE request_log ADD KEY ix_request_log_trace (trace_id);
ALTER TABLE audit_log ADD COLUMN trace_id CHAR(32) NULL, ALGORITHM=INSTANT;
ALTER TABLE audit_log ADD KEY ix_audit_log_trace (trace_id);
