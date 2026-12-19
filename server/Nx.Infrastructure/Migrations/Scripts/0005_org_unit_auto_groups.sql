-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Organization units (class / campus / team) and their explicit member assignments (prompt 164).
-- Each unit owns exactly one managed private-channel room; room membership is reconciled to the assignments
-- inside the same transaction as every assignment change.

CREATE TABLE IF NOT EXISTS org_unit (
    organization_id uuid NOT NULL REFERENCES organization(id),
    id              uuid NOT NULL,
    kind            smallint NOT NULL CHECK (kind IN (1, 2, 3)), -- 1 class, 2 campus, 3 team
    name            text NOT NULL CHECK (char_length(name) BETWEEN 1 AND 120),
    room_id         uuid NOT NULL,
    created_by      uuid NOT NULL,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id),
    UNIQUE (organization_id, room_id),
    FOREIGN KEY (organization_id, room_id) REFERENCES room (organization_id, id),
    FOREIGN KEY (organization_id, created_by) REFERENCES member (organization_id, id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_org_unit_name
    ON org_unit (organization_id, kind, lower(name));

CREATE TABLE IF NOT EXISTS org_unit_member (
    organization_id uuid NOT NULL,
    unit_id         uuid NOT NULL,
    member_id       uuid NOT NULL,
    assigned_by     uuid NOT NULL,
    assigned_at     timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, unit_id, member_id),
    FOREIGN KEY (organization_id, unit_id) REFERENCES org_unit (organization_id, id) ON DELETE CASCADE,
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id),
    FOREIGN KEY (organization_id, assigned_by) REFERENCES member (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_org_unit_member_by_member
    ON org_unit_member (organization_id, member_id);

ALTER TABLE org_unit ENABLE ROW LEVEL SECURITY;
ALTER TABLE org_unit FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_org_unit_org_isolation ON org_unit;
CREATE POLICY nx_org_unit_org_isolation ON org_unit
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE org_unit_member ENABLE ROW LEVEL SECURITY;
ALTER TABLE org_unit_member FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_org_unit_member_org_isolation ON org_unit_member;
CREATE POLICY nx_org_unit_member_org_isolation ON org_unit_member
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

GRANT SELECT, INSERT, UPDATE, DELETE ON org_unit, org_unit_member TO nx_app;
