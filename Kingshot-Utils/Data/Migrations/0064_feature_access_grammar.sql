-- The audience column holds the grammar `level[|plan:key]` (up to 120 characters). Old values (everyone, signed-in, owner, off,
-- plan:<key>) stay valid and no row is rewritten: a bare plan:<key> is read as owner plus that plan.
ALTER TABLE feature_access MODIFY audience VARCHAR(120) NOT NULL;
