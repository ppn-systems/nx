-- Migration 0003: Standalone Password Auth & 2-Tier Organization RBAC (No External Tenant Registry)

ALTER TABLE organization DROP COLUMN IF EXISTS registry_organization_id;
ALTER TABLE organization ADD COLUMN IF NOT EXISTS permission_epoch integer NOT NULL DEFAULT 1;

ALTER TABLE member ADD COLUMN IF NOT EXISTS password_hash text;
ALTER TABLE member ADD COLUMN IF NOT EXISTS must_change_password boolean NOT NULL DEFAULT false;
ALTER TABLE member ADD COLUMN IF NOT EXISTS permission_epoch integer NOT NULL DEFAULT 1;

CREATE UNIQUE INDEX IF NOT EXISTS ux_member_org_email
    ON member (organization_id, email_normalized)
    WHERE email_normalized IS NOT NULL;

CREATE TABLE IF NOT EXISTS organization_role (
    organization_id uuid NOT NULL REFERENCES organization(id),
    id              uuid NOT NULL,
    slug            text NOT NULL,
    display_name    text NOT NULL,
    priority        smallint NOT NULL,
    authority_tier  smallint NOT NULL,
    is_system       boolean NOT NULL DEFAULT false,
    permissions     text[] NOT NULL DEFAULT '{}',
    inherits        text[] NOT NULL DEFAULT '{}',
    created_at      timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id),
    UNIQUE (organization_id, slug)
);

ALTER TABLE organization_role ADD COLUMN IF NOT EXISTS inherits text[] NOT NULL DEFAULT '{}';

CREATE TABLE IF NOT EXISTS member_role (
    organization_id uuid NOT NULL,
    member_id       uuid NOT NULL,
    role_id         uuid NOT NULL,
    assigned_at     timestamptz NOT NULL DEFAULT now(),
    expires_at      timestamptz NULL,
    PRIMARY KEY (organization_id, member_id, role_id),
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id) ON DELETE CASCADE,
    FOREIGN KEY (organization_id, role_id) REFERENCES organization_role (organization_id, id) ON DELETE CASCADE
);

ALTER TABLE member_role ADD COLUMN IF NOT EXISTS expires_at timestamptz NULL;

CREATE INDEX IF NOT EXISTS ix_member_role_lookup ON member_role (organization_id, member_id);
CREATE INDEX IF NOT EXISTS ix_member_role_by_role ON member_role (organization_id, role_id);

ALTER TABLE organization_role ENABLE ROW LEVEL SECURITY;
ALTER TABLE organization_role FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_organization_role_org_isolation ON organization_role;
CREATE POLICY nx_organization_role_org_isolation ON organization_role
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE member_role ENABLE ROW LEVEL SECURITY;
ALTER TABLE member_role FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_member_role_org_isolation ON member_role;
CREATE POLICY nx_member_role_org_isolation ON member_role
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

GRANT SELECT, INSERT, UPDATE, DELETE ON organization_role, member_role TO nx_app;
