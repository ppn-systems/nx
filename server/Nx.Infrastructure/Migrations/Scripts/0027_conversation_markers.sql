-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Conversation markers (prompt 322): effective pin / mute / manual-unread value per conversation plus a push outbox the Zalo connector flushes. Idempotent, additive.
-- kind of the push row: 1 pin, 2 mute, 3 manual unread. muted_until NULL = not muted, a past value = expired, 9999-12-31 00:00:00+00 = forever.
CREATE TABLE IF NOT EXISTS omni_conversation_marker (
    organization_id     uuid        NOT NULL REFERENCES organization(id),
    conversation_id     uuid        NOT NULL,
    pinned              boolean     NOT NULL DEFAULT false,
    muted_until         timestamptz NULL,
    manual_unread       boolean     NOT NULL DEFAULT false,
    updated_at          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, conversation_id),
    FOREIGN KEY (organization_id, conversation_id) REFERENCES omni_conversation (organization_id, id)
);

-- One row per conversation and kind: the latest intent wins. previous_* is captured from the first intent of a streak and restored on revert.
CREATE TABLE IF NOT EXISTS omni_conversation_marker_push (
    organization_id         uuid        NOT NULL REFERENCES organization(id),
    conversation_id         uuid        NOT NULL,
    kind                    smallint    NOT NULL CHECK (kind IN (1, 2, 3)),
    channel_account_id      uuid        NOT NULL,
    owner_provider_uid      text        NOT NULL,
    desired_enabled         boolean     NOT NULL,
    desired_until           timestamptz NULL,
    previous_enabled        boolean     NOT NULL,
    previous_until          timestamptz NULL,
    requested_by_member_id  uuid        NOT NULL,
    intent_version          bigint      NOT NULL DEFAULT 1,
    attempts                smallint    NOT NULL DEFAULT 0,
    next_attempt_at         timestamptz NOT NULL DEFAULT now(),
    claimed_until           timestamptz NULL,
    last_error_code         text        NULL,
    created_at              timestamptz NOT NULL DEFAULT now(),
    updated_at              timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, conversation_id, kind),
    FOREIGN KEY (organization_id, conversation_id) REFERENCES omni_conversation (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_omni_conversation_marker_push_due
    ON omni_conversation_marker_push (organization_id, channel_account_id, next_attempt_at);

ALTER TABLE omni_conversation_marker ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_conversation_marker FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_conversation_marker_organization_isolation ON omni_conversation_marker;
CREATE POLICY nx_omni_conversation_marker_organization_isolation ON omni_conversation_marker
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_conversation_marker_push ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_conversation_marker_push FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_conversation_marker_push_organization_isolation ON omni_conversation_marker_push;
CREATE POLICY nx_omni_conversation_marker_push_organization_isolation ON omni_conversation_marker_push
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

GRANT SELECT, INSERT, UPDATE, DELETE ON omni_conversation_marker, omni_conversation_marker_push TO nx_app;

-- Wakes the connector: ids only (organization, conversation, channel account), never a provider id, uid or text.
CREATE OR REPLACE FUNCTION nx_omni_notify_marker() RETURNS trigger
    LANGUAGE plpgsql AS $$
BEGIN
    PERFORM pg_notify(
        'nx_omni_marker',
        NEW.organization_id::text || ':' || NEW.conversation_id::text || ':' || NEW.channel_account_id::text);
    RETURN NULL;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_conversation_marker_push_notify ON omni_conversation_marker_push;
CREATE TRIGGER trg_omni_conversation_marker_push_notify
    AFTER INSERT OR UPDATE OF intent_version ON omni_conversation_marker_push
    FOR EACH ROW EXECUTE FUNCTION nx_omni_notify_marker();
