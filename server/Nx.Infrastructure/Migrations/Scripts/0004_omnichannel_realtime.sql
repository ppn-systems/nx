-- Migration 0004: Omnichannel realtime support.
-- Adds per-member read positions (forced RLS) and NOTIFY triggers for connector-driven state changes
-- (channel account state, outbound delivery state). NOTIFY payloads carry ids only.

-- ============================================================================
-- 1. Per-member read position
-- ============================================================================

CREATE TABLE IF NOT EXISTS omni_conversation_read (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    conversation_id     uuid NOT NULL,
    member_id           uuid NOT NULL,
    last_read_seq       bigint NOT NULL DEFAULT 0,
    updated_at          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, conversation_id, member_id),
    FOREIGN KEY (organization_id, conversation_id) REFERENCES omni_conversation (organization_id, id)
);

ALTER TABLE omni_conversation_read ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_conversation_read FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_conversation_read_org_isolation ON omni_conversation_read;
CREATE POLICY nx_omni_conversation_read_org_isolation ON omni_conversation_read
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

GRANT SELECT, INSERT, UPDATE, DELETE ON omni_conversation_read TO nx_app;

-- ============================================================================
-- 2. NOTIFY triggers (ids only)
-- ============================================================================

CREATE OR REPLACE FUNCTION nx_omni_notify_account() RETURNS trigger
    LANGUAGE plpgsql AS $$
BEGIN
    PERFORM pg_notify('nx_omni_account', NEW.organization_id::text || ':' || NEW.id::text);
    RETURN NULL;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_channel_account_notify ON omni_channel_account;
CREATE TRIGGER trg_omni_channel_account_notify
    AFTER UPDATE OF state, state_reason, display_name ON omni_channel_account
    FOR EACH ROW EXECUTE FUNCTION nx_omni_notify_account();

CREATE OR REPLACE FUNCTION nx_omni_notify_delivery() RETURNS trigger
    LANGUAGE plpgsql AS $$
BEGIN
    PERFORM pg_notify(
        'nx_omni_delivery',
        NEW.organization_id::text || ':' || NEW.conversation_id::text || ':' || NEW.seq::text);
    RETURN NULL;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_message_delivery_notify ON omni_message;
CREATE TRIGGER trg_omni_message_delivery_notify
    AFTER UPDATE OF delivery_state ON omni_message
    FOR EACH ROW EXECUTE FUNCTION nx_omni_notify_delivery();
