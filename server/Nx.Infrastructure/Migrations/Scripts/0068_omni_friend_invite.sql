-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Friend requests a channel account receives (prompt 753): the card beside the message that carries the greeting. No name,
-- greeting or provider id of the person is stored here. A change of anything a client sees is a change of the message: it
-- moves the change cursor (0033) and is announced on nx_omni_friend_invite.
-- state: 1 waiting, 2 accepting, 3 declining, 4 accepted, 5 declined, 6 no longer open.
-- note: 0 none, 1 outcome not known, 2 refused by the provider.
-- Additive: a new table and columns with a default or nullable. Restore: the older release ignores them.
CREATE TABLE IF NOT EXISTS omni_friend_invite (
    organization_id   uuid        NOT NULL,
    conversation_id   uuid        NOT NULL,
    seq               bigint      NOT NULL,
    state             smallint    NOT NULL,
    note              smallint    NOT NULL DEFAULT 0,
    answer_request_id uuid        NULL,
    control_id        text        NULL,
    provider_at       timestamptz NULL,
    requested_at      timestamptz NOT NULL,
    closed_at         timestamptz NULL,
    version           int         NOT NULL DEFAULT 0,
    PRIMARY KEY (organization_id, conversation_id, seq),
    FOREIGN KEY (organization_id, conversation_id, seq)
        REFERENCES omni_message (organization_id, conversation_id, seq) ON DELETE CASCADE,
    CONSTRAINT ck_omni_friend_invite_state CHECK (state BETWEEN 1 AND 6),
    CONSTRAINT ck_omni_friend_invite_note CHECK (note BETWEEN 0 AND 2)
);

-- At most one open card in a conversation.
CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_friend_invite_open
    ON omni_friend_invite (organization_id, conversation_id) WHERE state <= 3;

ALTER TABLE omni_friend_invite ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_friend_invite FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_friend_invite_organization_isolation ON omni_friend_invite;
CREATE POLICY nx_omni_friend_invite_organization_isolation ON omni_friend_invite
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON omni_friend_invite TO nx_app;

DROP TRIGGER IF EXISTS trg_omni_friend_invite_change ON omni_friend_invite;
CREATE CONSTRAINT TRIGGER trg_omni_friend_invite_change
    AFTER UPDATE ON omni_friend_invite
    DEFERRABLE INITIALLY DEFERRED
    FOR EACH ROW
    WHEN ((OLD.state, OLD.note) IS DISTINCT FROM (NEW.state, NEW.note))
    EXECUTE FUNCTION nx_omni_stamp_message_change();

CREATE OR REPLACE FUNCTION nx_omni_notify_friend_invite() RETURNS trigger
    LANGUAGE plpgsql AS $$
BEGIN
    PERFORM pg_notify('nx_omni_friend_invite', NEW.organization_id::text || ':' || NEW.conversation_id::text || ':' || NEW.seq::text);
    RETURN NULL;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_friend_invite_notify ON omni_friend_invite;
CREATE TRIGGER trg_omni_friend_invite_notify
    AFTER UPDATE ON omni_friend_invite
    FOR EACH ROW
    WHEN ((OLD.state, OLD.note) IS DISTINCT FROM (NEW.state, NEW.note))
    EXECUTE FUNCTION nx_omni_notify_friend_invite();

-- The person behind the conversation is not a friend of the account. False means friend or not known.
ALTER TABLE omni_conversation
    ADD COLUMN IF NOT EXISTS is_stranger boolean NOT NULL DEFAULT false;

-- The ledger of friend calls also holds the answers: kind 4 accept, 5 decline, which name the card and no provider id.
ALTER TABLE omni_channel_friend_request
    ADD COLUMN IF NOT EXISTS conversation_id uuid NULL,
    ADD COLUMN IF NOT EXISTS seq bigint NULL,
    -- Set just before the one provider call of an answer, so that a command handed out twice is called once.
    ADD COLUMN IF NOT EXISTS started_at timestamptz NULL;
ALTER TABLE omni_channel_friend_request DROP CONSTRAINT IF EXISTS ck_omni_channel_friend_request_kind;
ALTER TABLE omni_channel_friend_request ADD CONSTRAINT ck_omni_channel_friend_request_kind CHECK (kind BETWEEN 1 AND 5);
ALTER TABLE omni_channel_friend_request DROP CONSTRAINT IF EXISTS ck_omni_channel_friend_request_card;
ALTER TABLE omni_channel_friend_request ADD CONSTRAINT ck_omni_channel_friend_request_card
    CHECK ((kind >= 4) = (conversation_id IS NOT NULL) AND (kind >= 4) = (seq IS NOT NULL));

CREATE INDEX IF NOT EXISTS ix_omni_channel_friend_request_card
    ON omni_channel_friend_request (organization_id, conversation_id, seq, created_at) WHERE kind >= 4;
