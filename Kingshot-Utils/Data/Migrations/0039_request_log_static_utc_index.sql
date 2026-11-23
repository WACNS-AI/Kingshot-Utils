-- request_log already has ix_request_log_utc (0013), which serves the window filter. The Traffic summaries always add
-- is_static = 0 (static files are excluded unless asked for), so this covers COUNT(*) and the bucket query from the index alone.
ALTER TABLE request_log ADD KEY ix_request_log_static_utc (is_static, utc);
