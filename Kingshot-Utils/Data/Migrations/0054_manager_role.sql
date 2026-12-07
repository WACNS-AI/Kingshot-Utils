-- The "manager" role: opens the staff part of the admin area (read-only unless the owner allows changes) without the owner's powers.
INSERT INTO roles (id, role_key, name) VALUES (3, 'manager', 'Manager');

-- The two manager switches live in their own row, not in the shared site settings record: other admin pages save that whole record
-- back, and would otherwise be able to undo the owner's change. Only the owner endpoint writes this row.
CREATE TABLE manager_switches (
    id TINYINT NOT NULL PRIMARY KEY,
    role_enabled TINYINT(1) NOT NULL,
    can_change TINYINT(1) NOT NULL,
    updated_utc DATETIME(6) NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

INSERT INTO manager_switches (id, role_enabled, can_change, updated_utc) VALUES (1, 1, 0, UTC_TIMESTAMP(6));
