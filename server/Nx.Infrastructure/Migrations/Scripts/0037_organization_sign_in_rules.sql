-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Sign-in rules an organization sets for itself (prompt 522). The defaults are the built-in values; a rule can only be stricter.
ALTER TABLE organization ADD COLUMN IF NOT EXISTS min_password_length smallint NOT NULL DEFAULT 8;
ALTER TABLE organization ADD COLUMN IF NOT EXISTS session_idle_days smallint NOT NULL DEFAULT 30;
ALTER TABLE organization ADD COLUMN IF NOT EXISTS session_max_days smallint NOT NULL DEFAULT 90;
ALTER TABLE organization ADD COLUMN IF NOT EXISTS max_devices smallint NOT NULL DEFAULT 0;
ALTER TABLE organization ADD COLUMN IF NOT EXISTS sign_in_rules_version integer NOT NULL DEFAULT 0;

ALTER TABLE organization DROP CONSTRAINT IF EXISTS organization_sign_in_rules_check;
ALTER TABLE organization ADD CONSTRAINT organization_sign_in_rules_check CHECK (
    min_password_length BETWEEN 8 AND 64
    AND session_idle_days BETWEEN 1 AND 30
    AND session_max_days BETWEEN 1 AND 90
    AND session_max_days >= session_idle_days
    AND max_devices BETWEEN 0 AND 20);
