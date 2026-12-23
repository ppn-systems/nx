-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- A role carries a revision that every write raises, so a change made from an old copy is refused instead of
-- overwriting. Numbers come from one sequence: a role deleted and created again under the same slug never repeats
-- one. Existing rows keep 1, without a table rewrite; the sequence starts above it.

CREATE SEQUENCE IF NOT EXISTS organization_role_revision_seq AS bigint START WITH 2;

ALTER TABLE organization_role ADD COLUMN IF NOT EXISTS revision bigint NOT NULL DEFAULT 1;

ALTER TABLE organization_role ALTER COLUMN revision SET DEFAULT nextval('organization_role_revision_seq');

GRANT USAGE ON SEQUENCE organization_role_revision_seq TO nx_app;
