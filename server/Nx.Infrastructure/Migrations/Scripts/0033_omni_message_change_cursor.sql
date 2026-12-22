-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Change cursor of channel messages: every insert and every change a client shows stamps omni_message.mod_seq.

-- Rows that exist now get 1 (a client that starts from nothing reads the newest page once and stands at 1);
-- the counter starts at 2.
ALTER TABLE omni_message ADD COLUMN IF NOT EXISTS mod_seq bigint NOT NULL DEFAULT 1;
ALTER TABLE omni_message ALTER COLUMN mod_seq SET DEFAULT 0;

CREATE INDEX IF NOT EXISTS ix_omni_message_change
    ON omni_message (organization_id, conversation_id, mod_seq);

CREATE TABLE IF NOT EXISTS omni_change_counter (
    organization_id uuid NOT NULL REFERENCES organization(id),
    last_mod_seq    bigint NOT NULL,
    PRIMARY KEY (organization_id)
);

ALTER TABLE omni_change_counter ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_change_counter FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_change_counter_organization_isolation ON omni_change_counter;
CREATE POLICY nx_omni_change_counter_organization_isolation ON omni_change_counter
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON omni_change_counter TO nx_app;

-- Runs at COMMIT (deferred). The counter row stays locked until the commit ends, so a higher value can only
-- become visible after every lower one. It is one row per organization and the last lock a transaction takes:
-- no other lock is acquired while it is held, so two writers cannot deadlock on it.
CREATE OR REPLACE FUNCTION nx_omni_stamp_message_change() RETURNS trigger
    LANGUAGE plpgsql AS $$
DECLARE
    next_mod_seq bigint;
BEGIN
    INSERT INTO omni_change_counter AS t (organization_id, last_mod_seq)
    VALUES (NEW.organization_id, 2)
    ON CONFLICT (organization_id) DO UPDATE SET last_mod_seq = t.last_mod_seq + 1
    RETURNING last_mod_seq INTO next_mod_seq;

    UPDATE omni_message
    SET mod_seq = next_mod_seq
    WHERE organization_id = NEW.organization_id AND conversation_id = NEW.conversation_id AND seq = NEW.seq;
    RETURN NULL;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_message_change_insert ON omni_message;
CREATE CONSTRAINT TRIGGER trg_omni_message_change_insert
    AFTER INSERT ON omni_message
    DEFERRABLE INITIALLY DEFERRED
    FOR EACH ROW EXECUTE FUNCTION nx_omni_stamp_message_change();

-- Every column counts, a column added later too. Only these are never shown to a client: the cursor itself and
-- the provider's ids.
DROP TRIGGER IF EXISTS trg_omni_message_change_update ON omni_message;
CREATE CONSTRAINT TRIGGER trg_omni_message_change_update
    AFTER UPDATE ON omni_message
    DEFERRABLE INITIALLY DEFERRED
    FOR EACH ROW
    WHEN ((to_jsonb(OLD) - ARRAY['mod_seq', 'provider_message_id', 'provider_cli_message_id'])
          IS DISTINCT FROM (to_jsonb(NEW) - ARRAY['mod_seq', 'provider_message_id', 'provider_cli_message_id']))
    EXECUTE FUNCTION nx_omni_stamp_message_change();

-- A changed mention is a change of its message. The message row is locked at once, so that the deferred stamp
-- takes no new row lock while it holds the counter.
CREATE OR REPLACE FUNCTION nx_omni_lock_mentioned_message() RETURNS trigger
    LANGUAGE plpgsql AS $$
BEGIN
    PERFORM 1
    FROM omni_message
    WHERE organization_id = NEW.organization_id AND conversation_id = NEW.conversation_id AND seq = NEW.seq
    FOR NO KEY UPDATE;
    RETURN NULL;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_message_mention_lock ON omni_message_mention;
CREATE TRIGGER trg_omni_message_mention_lock
    AFTER UPDATE ON omni_message_mention
    FOR EACH ROW EXECUTE FUNCTION nx_omni_lock_mentioned_message();

DROP TRIGGER IF EXISTS trg_omni_message_mention_change ON omni_message_mention;
CREATE CONSTRAINT TRIGGER trg_omni_message_mention_change
    AFTER UPDATE ON omni_message_mention
    DEFERRABLE INITIALLY DEFERRED
    FOR EACH ROW EXECUTE FUNCTION nx_omni_stamp_message_change();
