-- One eligibility rule per action (who may register codes, sign up, claim all ...). Creates the table only: the rows are seeded at
-- first use by EligibilityRuleStore from the four old gate settings (a SQL migration cannot read them out of site_settings.json).
-- Planned as 0062 in the Q1 plan; renumbered to 0065. legacy_scope=1 marks a row whose scope and alliance list still follow the old
-- site setting (giftcodes.register, signups.join); saving the row in /admin/eligibility clears it. Dropped with the old settings (S1-5).
CREATE TABLE eligibility_rules (
    action_key VARCHAR(60) NOT NULL PRIMARY KEY,
    enabled TINYINT(1) NOT NULL DEFAULT 1,
    min_level VARCHAR(10) NOT NULL,
    own_only TINYINT(1) NOT NULL,
    other_min_level VARCHAR(10) NOT NULL,
    scope VARCHAR(20) NOT NULL,
    min_role TINYINT NULL,
    on_unknown VARCHAR(5) NOT NULL,
    scope_alliances VARCHAR(400) NULL,
    legacy_scope TINYINT(1) NOT NULL DEFAULT 0,
    updated_utc DATETIME(6) NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
