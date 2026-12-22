-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Change cursor of channel messages: every insert and every change a client shows stamps the message's row in
-- omni_message_change.
--
-- Locks. A writer takes its conversation and message locks as before. At COMMIT the deferred stamp takes the
-- organization's counter row, then writes rows of omni_message_change, which only a holder of that counter writes.
-- Neither table has a foreign key, and no other row may be written or locked while the counter is held: PostgreSQL
-- re-checks a row's foreign keys when a transaction updates a row it already wrote, and that check locks the
-- parent (a conversation that a send holds, a quoted message that an erasure holds).
--
-- Cost. Every row updates the counter row once more in the same transaction and the dead versions stay until the
-- commit, so commit time grows faster than the row count (PostgreSQL 17: 500 rows 0.02 s, 1000 rows 0.04 s,
-- 5000 rows 0.36 s), and other commits of the organization that change messages wait for it. A mass update of
-- omni_message must be chunked (1000 rows, as erasure does, or fewer).

CREATE TABLE IF NOT EXISTS omni_message_change (
    organization_id uuid NOT NULL,
    conversation_id uuid NOT NULL,
    seq             bigint NOT NULL,
    mod_seq         bigint NOT NULL,
    PRIMARY KEY (organization_id, conversation_id, seq)
);

CREATE INDEX IF NOT EXISTS ix_omni_message_change
    ON omni_message_change (organization_id, conversation_id, mod_seq);

-- Rows that exist now get 1 (a client that starts from nothing reads the newest page once and stands at 1);
-- the counter starts at 2. omni_message is FORCE ROW LEVEL SECURITY and a migration sets no organization: lift
-- FORCE for this one cross-organization read and restore it at once (same transaction, as 0016 does for room).
ALTER TABLE omni_message NO FORCE ROW LEVEL SECURITY;
INSERT INTO omni_message_change (organization_id, conversation_id, seq, mod_seq)
SELECT organization_id, conversation_id, seq, 1 FROM omni_message
ON CONFLICT (organization_id, conversation_id, seq) DO NOTHING;
ALTER TABLE omni_message FORCE ROW LEVEL SECURITY;

CREATE TABLE IF NOT EXISTS omni_change_counter (
    organization_id uuid NOT NULL,
    last_mod_seq    bigint NOT NULL,
    PRIMARY KEY (organization_id)
);

ALTER TABLE omni_message_change ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_message_change FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_message_change_organization_isolation ON omni_message_change;
CREATE POLICY nx_omni_message_change_organization_isolation ON omni_message_change
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON omni_message_change TO nx_app;

ALTER TABLE omni_change_counter ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_change_counter FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_change_counter_organization_isolation ON omni_change_counter;
CREATE POLICY nx_omni_change_counter_organization_isolation ON omni_change_counter
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON omni_change_counter TO nx_app;

-- Runs at COMMIT (deferred). The counter row stays locked until the commit ends, so a higher value can only
-- become visible after every lower one. NEW is a message or a mention row; both carry the message's key.
CREATE OR REPLACE FUNCTION nx_omni_stamp_message_change() RETURNS trigger
    LANGUAGE plpgsql AS $$
DECLARE
    next_mod_seq bigint;
BEGIN
    INSERT INTO omni_change_counter AS t (organization_id, last_mod_seq)
    VALUES (NEW.organization_id, 2)
    ON CONFLICT (organization_id) DO UPDATE SET last_mod_seq = t.last_mod_seq + 1
    RETURNING last_mod_seq INTO next_mod_seq;

    INSERT INTO omni_message_change (organization_id, conversation_id, seq, mod_seq)
    VALUES (NEW.organization_id, NEW.conversation_id, NEW.seq, next_mod_seq)
    ON CONFLICT (organization_id, conversation_id, seq) DO UPDATE SET mod_seq = EXCLUDED.mod_seq;
    RETURN NULL;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_message_change_insert ON omni_message;
CREATE CONSTRAINT TRIGGER trg_omni_message_change_insert
    AFTER INSERT ON omni_message
    DEFERRABLE INITIALLY DEFERRED
    FOR EACH ROW EXECUTE FUNCTION nx_omni_stamp_message_change();

-- Every column counts, a column added later too. Only these are never shown to a client: the provider's ids.
DROP TRIGGER IF EXISTS trg_omni_message_change_update ON omni_message;
CREATE CONSTRAINT TRIGGER trg_omni_message_change_update
    AFTER UPDATE ON omni_message
    DEFERRABLE INITIALLY DEFERRED
    FOR EACH ROW
    WHEN ((to_jsonb(OLD) - ARRAY['provider_message_id', 'provider_cli_message_id'])
          IS DISTINCT FROM (to_jsonb(NEW) - ARRAY['provider_message_id', 'provider_cli_message_id']))
    EXECUTE FUNCTION nx_omni_stamp_message_change();

-- A changed mention is a change of its message.
DROP TRIGGER IF EXISTS trg_omni_message_mention_change ON omni_message_mention;
CREATE CONSTRAINT TRIGGER trg_omni_message_mention_change
    AFTER UPDATE ON omni_message_mention
    DEFERRABLE INITIALLY DEFERRED
    FOR EACH ROW EXECUTE FUNCTION nx_omni_stamp_message_change();
