-- Migration 0001: Identity, Tenancy, Device Sessions, Audit Log, and Row-Level Security

CREATE EXTENSION IF NOT EXISTS unaccent;
CREATE EXTENSION IF NOT EXISTS pg_trgm;

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_ts_config WHERE cfgname = 'nx_vi') THEN
        CREATE TEXT SEARCH CONFIGURATION nx_vi (COPY = pg_catalog.simple);
        ALTER TEXT SEARCH CONFIGURATION nx_vi
            ALTER MAPPING FOR asciiword, asciihword, hword_asciipart, word, hword, hword_part
            WITH unaccent, simple;
    END IF;
END
$$;

CREATE OR REPLACE FUNCTION nx_unaccent(text) RETURNS text
    LANGUAGE sql IMMUTABLE PARALLEL SAFE STRICT
    RETURN public.unaccent('public.unaccent'::regdictionary, $1);

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_app') THEN
        CREATE ROLE nx_app NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS;
    END IF;
END
$$;

GRANT USAGE ON SCHEMA public TO nx_app;
GRANT EXECUTE ON FUNCTION nx_unaccent(text) TO nx_app;

-- Global allowlisted tables (pre-auth / tenant bootstrap only)

CREATE TABLE IF NOT EXISTS organization (
    id                      uuid PRIMARY KEY,
    registry_organization_id text NOT NULL UNIQUE,
    slug                    text NOT NULL UNIQUE,
    name                    text NOT NULL,
    status                  smallint NOT NULL,
    allowed_google_domains  text[] NOT NULL DEFAULT '{}',
    allowed_entra_tenants   text[] NOT NULL DEFAULT '{}',
    allow_consumer_google   boolean NOT NULL DEFAULT false,
    home_websocket_url      text,
    created_at              timestamptz NOT NULL DEFAULT now()
);

-- Tenant tables (strictly organization-isolated + FORCE ROW LEVEL SECURITY)

CREATE TABLE IF NOT EXISTS member (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    id                  uuid NOT NULL,
    display_name        text NOT NULL,
    name_search         text GENERATED ALWAYS AS (lower(nx_unaccent(display_name))) STORED,
    email_normalized    text,
    organization_role   smallint NOT NULL,
    capabilities        integer NOT NULL DEFAULT 0,
    status              smallint NOT NULL,
    last_seen_at        timestamptz,
    created_at          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_member_name_trgm ON member USING gin (name_search gin_trgm_ops);
CREATE INDEX IF NOT EXISTS ix_member_org ON member (organization_id, status);

CREATE TABLE IF NOT EXISTS external_identity (
    provider            smallint NOT NULL,
    issuer_key          text NOT NULL,
    subject             text NOT NULL,
    organization_id     uuid NOT NULL,
    member_id           uuid NOT NULL,
    bound_at            timestamptz NOT NULL DEFAULT now(),
    last_seen_at        timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (provider, issuer_key, subject),
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id)
);

CREATE TABLE IF NOT EXISTS account_invite (
    organization_id     uuid NOT NULL,
    id                  uuid NOT NULL,
    member_id           uuid NOT NULL,
    email_normalized    text NOT NULL,
    token_hash          bytea NOT NULL,
    expires_at          timestamptz NOT NULL,
    consumed_at         timestamptz,
    created_by          uuid NOT NULL,
    created_at          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_account_invite_pending_email
    ON account_invite (organization_id, email_normalized)
    WHERE consumed_at IS NULL;

CREATE TABLE IF NOT EXISTS device_session (
    organization_id     uuid NOT NULL,
    id                  uuid NOT NULL,
    member_id           uuid NOT NULL,
    device_id           uuid NOT NULL,
    device_name         text NOT NULL,
    token_hash          bytea NOT NULL,
    prev_token_hash     bytea,
    prev_valid_until    timestamptz,
    retired_hash_1      bytea,
    retired_hash_2      bytea,
    retired_hash_3      bytea,
    created_at          timestamptz NOT NULL DEFAULT now(),
    last_seen_at        timestamptz NOT NULL DEFAULT now(),
    idle_expires_at     timestamptz NOT NULL,
    absolute_expires_at timestamptz NOT NULL,
    revoked_at          timestamptz,
    revoke_reason       smallint,
    revocation_epoch    integer NOT NULL DEFAULT 1,
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_device_session_member_device
    ON device_session (organization_id, member_id, device_id)
    WHERE revoked_at IS NULL;

CREATE TABLE IF NOT EXISTS device_session_token_lookup (
    token_hash          bytea PRIMARY KEY,
    organization_id     uuid NOT NULL,
    session_id          uuid NOT NULL,
    FOREIGN KEY (organization_id, session_id) REFERENCES device_session (organization_id, id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS ix_device_session_token_lookup_session
    ON device_session_token_lookup (organization_id, session_id);

CREATE TABLE IF NOT EXISTS audit_log (
    organization_id     uuid NOT NULL,
    id                  uuid NOT NULL,
    actor_member_id     uuid,
    target_member_id    uuid,
    target_session_id   uuid,
    action              smallint NOT NULL,
    detail_json         jsonb,
    created_at          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_audit_log_org_at ON audit_log (organization_id, created_at DESC);

-- Enable and force Row-Level Security on all tenant tables (fail-closed when nx.organization_id is unset).

ALTER TABLE member ENABLE ROW LEVEL SECURITY;
ALTER TABLE member FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_member_org_isolation ON member;
CREATE POLICY nx_member_org_isolation ON member
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE account_invite ENABLE ROW LEVEL SECURITY;
ALTER TABLE account_invite FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_account_invite_org_isolation ON account_invite;
CREATE POLICY nx_account_invite_org_isolation ON account_invite
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE device_session ENABLE ROW LEVEL SECURITY;
ALTER TABLE device_session FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_device_session_org_isolation ON device_session;
CREATE POLICY nx_device_session_org_isolation ON device_session
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE audit_log ENABLE ROW LEVEL SECURITY;
ALTER TABLE audit_log FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_audit_log_org_isolation ON audit_log;
CREATE POLICY nx_audit_log_org_isolation ON audit_log
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

GRANT SELECT, INSERT, UPDATE, DELETE ON organization, external_identity, device_session_token_lookup, member, account_invite, device_session TO nx_app;
GRANT SELECT, INSERT ON audit_log TO nx_app;
