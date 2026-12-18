-- Migration 0002: Omnichannel (Zalo personal + Facebook Page Messenger) schema.
-- Tenant tables use forced RLS keyed on nx.organization_id (same pattern as 0001).
-- The only global table is omni_channel_account_registry (ids only, no PII) so satellites can
-- discover channel accounts before entering a per-organization session.
-- NOTIFY payloads carry ids only, never names, phone numbers, or message text.

-- ============================================================================
-- 1. Global registry (no RLS, no PII)
-- ============================================================================

CREATE TABLE IF NOT EXISTS omni_channel_account_registry (
    channel_account_id  uuid PRIMARY KEY,
    organization_id     uuid NOT NULL REFERENCES organization(id),
    channel_kind        smallint NOT NULL,
    created_at          timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_omni_registry_kind ON omni_channel_account_registry (channel_kind);

-- ============================================================================
-- 2. Tenant tables
-- ============================================================================

-- channel_kind: 1 zalo_personal, 2 facebook_page
-- state: 1 connecting, 2 active, 3 degraded, 4 needs_relogin, 5 disabled
-- session_material_encrypted holds ciphertext only (encrypted by the connector, never by the store).
CREATE TABLE IF NOT EXISTS omni_channel_account (
    organization_id             uuid NOT NULL REFERENCES organization(id),
    id                          uuid NOT NULL,
    channel_kind                smallint NOT NULL,
    display_name                text NOT NULL,
    external_account_uid        text NULL,
    state                       smallint NOT NULL,
    state_reason                text NOT NULL DEFAULT '',
    session_material_encrypted  bytea NULL,
    proxy_url                   text NULL,
    created_by_member_id        uuid NOT NULL,
    created_at                  timestamptz NOT NULL DEFAULT now(),
    updated_at                  timestamptz NOT NULL DEFAULT now(),
    last_connected_at           timestamptz NULL,
    PRIMARY KEY (organization_id, id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_channel_account_external
    ON omni_channel_account (organization_id, channel_kind, external_account_uid)
    WHERE external_account_uid IS NOT NULL;

CREATE TABLE IF NOT EXISTS omni_contact (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    id                  uuid NOT NULL,
    display_name        text NOT NULL,
    display_name_folded text GENERATED ALWAYS AS (nx_unaccent(lower(display_name))) STORED,
    phone               text NULL,
    avatar_object_id    uuid NULL,
    merged_into_id      uuid NULL,
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_omni_contact_name_trgm
    ON omni_contact USING gin (display_name_folded gin_trgm_ops);

CREATE TABLE IF NOT EXISTS omni_channel_identity (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    id                  uuid NOT NULL,
    contact_id          uuid NOT NULL,
    channel_account_id  uuid NOT NULL,
    provider_user_id    text NOT NULL,
    display_name        text NOT NULL,
    avatar_url          text NULL,
    created_at          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, contact_id) REFERENCES omni_contact (organization_id, id),
    FOREIGN KEY (organization_id, channel_account_id) REFERENCES omni_channel_account (organization_id, id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_channel_identity_provider
    ON omni_channel_identity (organization_id, channel_account_id, provider_user_id);

CREATE INDEX IF NOT EXISTS ix_omni_channel_identity_contact
    ON omni_channel_identity (organization_id, contact_id);

-- state: 1 open, 2 pending, 3 resolved
CREATE TABLE IF NOT EXISTS omni_conversation (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    id                  uuid NOT NULL,
    channel_account_id  uuid NOT NULL,
    contact_id          uuid NOT NULL,
    provider_thread_id  text NOT NULL,
    state               smallint NOT NULL,
    last_seq            bigint NOT NULL DEFAULT 0,
    last_message_at     timestamptz NULL,
    last_inbound_at     timestamptz NULL,
    assignee_member_ids uuid[] NOT NULL DEFAULT '{}',
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, channel_account_id) REFERENCES omni_channel_account (organization_id, id),
    FOREIGN KEY (organization_id, contact_id) REFERENCES omni_contact (organization_id, id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_conversation_thread
    ON omni_conversation (organization_id, channel_account_id, provider_thread_id);

CREATE INDEX IF NOT EXISTS ix_omni_conversation_recent
    ON omni_conversation (organization_id, last_message_at DESC);

-- direction: 1 inbound, 2 outbound, 3 internal_note
-- delivery_state: 0 none, 1 pending, 2 sent, 3 failed
CREATE TABLE IF NOT EXISTS omni_message (
    organization_id           uuid NOT NULL REFERENCES organization(id),
    conversation_id           uuid NOT NULL,
    seq                       bigint NOT NULL,
    id                        uuid NOT NULL,
    direction                 smallint NOT NULL,
    provider_message_id       text NULL,
    client_message_id         uuid NULL,
    sender_member_id          uuid NULL,
    body                      text NOT NULL DEFAULT '',
    attachment_object_id      uuid NULL,
    attachment_file_name      text NOT NULL DEFAULT '',
    attachment_content_type   text NOT NULL DEFAULT '',
    attachment_size_bytes     bigint NOT NULL DEFAULT 0,
    delivery_state            smallint NOT NULL,
    created_at                timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, conversation_id, seq),
    FOREIGN KEY (organization_id, conversation_id) REFERENCES omni_conversation (organization_id, id),
    CONSTRAINT ck_omni_message_note_not_provider CHECK (direction <> 3 OR provider_message_id IS NULL)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_message_id
    ON omni_message (organization_id, id);

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_message_provider
    ON omni_message (organization_id, conversation_id, provider_message_id)
    WHERE provider_message_id IS NOT NULL;

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_message_client
    ON omni_message (organization_id, conversation_id, client_message_id)
    WHERE client_message_id IS NOT NULL;

CREATE TABLE IF NOT EXISTS omni_inbound_event (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    id                  uuid NOT NULL,
    channel_account_id  uuid NOT NULL,
    provider_event_key  text NOT NULL,
    payload             jsonb NOT NULL,
    received_at         timestamptz NOT NULL DEFAULT now(),
    claimed_at          timestamptz NULL,
    processed_at        timestamptz NULL,
    attempts            smallint NOT NULL DEFAULT 0,
    last_error          text NOT NULL DEFAULT '',
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, channel_account_id) REFERENCES omni_channel_account (organization_id, id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_inbound_event_key
    ON omni_inbound_event (organization_id, channel_account_id, provider_event_key);

CREATE INDEX IF NOT EXISTS ix_omni_inbound_event_pending
    ON omni_inbound_event (organization_id, received_at)
    WHERE processed_at IS NULL;

-- state: 1 pending, 2 sending, 3 sent, 4 failed
CREATE TABLE IF NOT EXISTS omni_outbound_job (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    id                  uuid NOT NULL,
    channel_account_id  uuid NOT NULL,
    conversation_id     uuid NOT NULL,
    message_id          uuid NOT NULL,
    state               smallint NOT NULL,
    attempts            smallint NOT NULL DEFAULT 0,
    due_at              timestamptz NOT NULL DEFAULT now(),
    last_error          text NOT NULL DEFAULT '',
    provider_message_id text NULL,
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, message_id) REFERENCES omni_message (organization_id, id),
    FOREIGN KEY (organization_id, channel_account_id) REFERENCES omni_channel_account (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_omni_outbound_job_pending
    ON omni_outbound_job (organization_id, channel_account_id, due_at)
    WHERE state = 1;

-- kind: 1 start_qr_login, 2 cancel_qr_login, 3 disconnect_account, 4 reconnect_account
-- state: 1 pending, 2 running, 3 succeeded, 4 failed, 5 expired, 6 cancelled
CREATE TABLE IF NOT EXISTS omni_connector_command (
    organization_id         uuid NOT NULL REFERENCES organization(id),
    id                      uuid NOT NULL,
    channel_kind            smallint NOT NULL,
    channel_account_id      uuid NULL,
    kind                    smallint NOT NULL,
    state                   smallint NOT NULL,
    requested_by_member_id  uuid NOT NULL,
    result                  jsonb NOT NULL DEFAULT '{}',
    created_at              timestamptz NOT NULL DEFAULT now(),
    updated_at              timestamptz NOT NULL DEFAULT now(),
    expires_at              timestamptz NOT NULL,
    PRIMARY KEY (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_omni_connector_command_pending
    ON omni_connector_command (organization_id, channel_kind, created_at)
    WHERE state = 1;

-- ============================================================================
-- 3. Triggers: internal notes never leave Nx; NOTIFY carries ids only
-- ============================================================================

CREATE OR REPLACE FUNCTION nx_omni_outbound_job_guard() RETURNS trigger
    LANGUAGE plpgsql AS $$
DECLARE
    v_direction smallint;
BEGIN
    SELECT direction INTO v_direction
    FROM omni_message
    WHERE organization_id = NEW.organization_id AND id = NEW.message_id;

    IF v_direction = 3 THEN
        RAISE EXCEPTION 'internal notes cannot be queued for outbound delivery'
            USING ERRCODE = 'check_violation';
    END IF;

    RETURN NEW;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_outbound_job_guard ON omni_outbound_job;
CREATE TRIGGER trg_omni_outbound_job_guard
    BEFORE INSERT ON omni_outbound_job
    FOR EACH ROW EXECUTE FUNCTION nx_omni_outbound_job_guard();

CREATE OR REPLACE FUNCTION nx_omni_notify_inbound() RETURNS trigger
    LANGUAGE plpgsql AS $$
BEGIN
    PERFORM pg_notify('nx_omni_inbound', NEW.organization_id::text || ':' || NEW.id::text);
    RETURN NULL;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_inbound_event_notify ON omni_inbound_event;
CREATE TRIGGER trg_omni_inbound_event_notify
    AFTER INSERT ON omni_inbound_event
    FOR EACH ROW EXECUTE FUNCTION nx_omni_notify_inbound();

CREATE OR REPLACE FUNCTION nx_omni_notify_outbound() RETURNS trigger
    LANGUAGE plpgsql AS $$
BEGIN
    PERFORM pg_notify(
        'nx_omni_outbound',
        NEW.organization_id::text || ':' || NEW.id::text || ':' || NEW.channel_account_id::text);
    RETURN NULL;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_outbound_job_notify ON omni_outbound_job;
CREATE TRIGGER trg_omni_outbound_job_notify
    AFTER INSERT ON omni_outbound_job
    FOR EACH ROW EXECUTE FUNCTION nx_omni_notify_outbound();

CREATE OR REPLACE FUNCTION nx_omni_notify_command() RETURNS trigger
    LANGUAGE plpgsql AS $$
BEGIN
    PERFORM pg_notify('nx_omni_command', NEW.organization_id::text || ':' || NEW.id::text);
    RETURN NULL;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_connector_command_notify ON omni_connector_command;
CREATE TRIGGER trg_omni_connector_command_notify
    AFTER INSERT ON omni_connector_command
    FOR EACH ROW EXECUTE FUNCTION nx_omni_notify_command();

CREATE OR REPLACE FUNCTION nx_omni_notify_command_result() RETURNS trigger
    LANGUAGE plpgsql AS $$
BEGIN
    PERFORM pg_notify('nx_omni_command_result', NEW.organization_id::text || ':' || NEW.id::text);
    RETURN NULL;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_connector_command_result_notify ON omni_connector_command;
CREATE TRIGGER trg_omni_connector_command_result_notify
    AFTER UPDATE OF state, result ON omni_connector_command
    FOR EACH ROW EXECUTE FUNCTION nx_omni_notify_command_result();

-- ============================================================================
-- 4. Forced Row-Level Security (fail-closed when nx.organization_id is unset)
-- ============================================================================

ALTER TABLE omni_channel_account ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_channel_account FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_channel_account_org_isolation ON omni_channel_account;
CREATE POLICY nx_omni_channel_account_org_isolation ON omni_channel_account
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_contact ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_contact FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_contact_org_isolation ON omni_contact;
CREATE POLICY nx_omni_contact_org_isolation ON omni_contact
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_channel_identity ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_channel_identity FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_channel_identity_org_isolation ON omni_channel_identity;
CREATE POLICY nx_omni_channel_identity_org_isolation ON omni_channel_identity
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_conversation ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_conversation FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_conversation_org_isolation ON omni_conversation;
CREATE POLICY nx_omni_conversation_org_isolation ON omni_conversation
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_message ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_message FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_message_org_isolation ON omni_message;
CREATE POLICY nx_omni_message_org_isolation ON omni_message
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_inbound_event ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_inbound_event FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_inbound_event_org_isolation ON omni_inbound_event;
CREATE POLICY nx_omni_inbound_event_org_isolation ON omni_inbound_event
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_outbound_job ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_outbound_job FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_outbound_job_org_isolation ON omni_outbound_job;
CREATE POLICY nx_omni_outbound_job_org_isolation ON omni_outbound_job
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_connector_command ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_connector_command FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_connector_command_org_isolation ON omni_connector_command;
CREATE POLICY nx_omni_connector_command_org_isolation ON omni_connector_command
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

-- ============================================================================
-- 5. Runtime Application Role Grants
-- ============================================================================

GRANT SELECT, INSERT ON omni_channel_account_registry TO nx_app;

GRANT SELECT, INSERT, UPDATE, DELETE ON
    omni_channel_account,
    omni_contact,
    omni_channel_identity,
    omni_conversation,
    omni_message,
    omni_inbound_event,
    omni_outbound_job,
    omni_connector_command
TO nx_app;
