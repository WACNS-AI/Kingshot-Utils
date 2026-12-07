-- The "manager" role: opens the staff part of the admin area (read-only unless the owner allows changes) without the owner's powers.
INSERT INTO roles (id, role_key, name) VALUES (3, 'manager', 'Manager');
