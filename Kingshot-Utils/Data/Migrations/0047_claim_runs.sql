-- One row per "Claim all" or "Redeem now" press, and one row per code in it, so the page can show results as they arrive.
-- active_user_id equals user_id while the run is queued or running and is NULL once it is over; its unique key allows one
-- active run per user (several finished rows may hold NULL).
-- lease_until_utc: the node processing a run keeps pushing it forward; an active run whose lease has passed belongs to a node
-- that has gone, and any node may mark it interrupted.
CREATE TABLE claim_runs (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    user_id BIGINT NOT NULL,
    active_user_id BIGINT NULL,
    governor_id VARCHAR(20) NOT NULL,
    status ENUM('queued','running','done','interrupted') NOT NULL DEFAULT 'queued',
    stop_reason VARCHAR(20) NOT NULL DEFAULT 'None',
    capped BOOLEAN NOT NULL DEFAULT FALSE,
    started_utc DATETIME(6) NOT NULL,
    lease_until_utc DATETIME(6) NOT NULL,
    finished_utc DATETIME(6) NULL,
    UNIQUE KEY ux_claim_runs_active (active_user_id),
    KEY ix_claim_runs_user (user_id, id),
    KEY ix_claim_runs_finished (finished_utc),
    KEY ix_claim_runs_lease (status, lease_until_utc),
    CONSTRAINT fk_claim_runs_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

-- result: NULL while waiting, then a RedeemOutcome name, or 'Skipped'.
CREATE TABLE claim_run_codes (
    run_id BIGINT NOT NULL,
    position INT NOT NULL,
    code_id BIGINT NOT NULL,
    code VARCHAR(40) NOT NULL,
    result VARCHAR(20) NULL,
    updated_utc DATETIME(6) NULL,
    PRIMARY KEY (run_id, position),
    CONSTRAINT fk_claim_run_codes_run FOREIGN KEY (run_id) REFERENCES claim_runs (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
