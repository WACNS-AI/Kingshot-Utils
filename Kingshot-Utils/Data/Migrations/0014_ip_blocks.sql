-- Blocked client addresses: one IP or a CIDR range each, optionally until a date.
CREATE TABLE ip_blocks (
    id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    network VARCHAR(50) NOT NULL,
    reason VARCHAR(200) NULL,
    created_utc DATETIME(6) NOT NULL,
    created_by_user_id BIGINT NULL,
    expires_utc DATETIME(6) NULL,
    UNIQUE KEY ux_ip_blocks_network (network)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
