CREATE TABLE users (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    display_name VARCHAR(100) NOT NULL,
    avatar_url VARCHAR(500) NULL,
    email VARCHAR(254) NULL,
    email_verified BOOL NOT NULL DEFAULT 0,
    verified_email VARCHAR(254) AS (CASE WHEN email_verified THEN email END) STORED,
    password_hash VARCHAR(500) NULL,
    security_stamp CHAR(32) NOT NULL,
    created_utc DATETIME(6) NOT NULL,
    last_seen_utc DATETIME(6) NULL,
    banned_utc DATETIME(6) NULL,
    UNIQUE KEY ux_users_verified_email (verified_email)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE user_logins (
    provider VARCHAR(20) NOT NULL,
    provider_key VARCHAR(200) NOT NULL,
    user_id BIGINT NOT NULL,
    email VARCHAR(254) NULL,
    email_verified BOOL NOT NULL DEFAULT 0,
    display_name VARCHAR(100) NULL,
    created_utc DATETIME(6) NOT NULL,
    PRIMARY KEY (provider, provider_key),
    UNIQUE KEY ux_user_logins_user_provider (user_id, provider),
    CONSTRAINT fk_user_logins_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE roles (
    id TINYINT NOT NULL PRIMARY KEY,
    role_key VARCHAR(30) NOT NULL,
    name VARCHAR(60) NOT NULL,
    UNIQUE KEY ux_roles_key (role_key)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

INSERT INTO roles (id, role_key, name) VALUES (1, 'user', 'User'), (2, 'owner', 'Owner');

CREATE TABLE user_roles (
    user_id BIGINT NOT NULL,
    role_id TINYINT NOT NULL,
    PRIMARY KEY (user_id, role_id),
    CONSTRAINT fk_user_roles_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE,
    CONSTRAINT fk_user_roles_role FOREIGN KEY (role_id) REFERENCES roles (id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
