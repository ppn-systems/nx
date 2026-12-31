-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Polls of channel groups (prompt 750): the mirror of a provider poll beside its message. No voter, voter id or creator id
-- is stored. A change of anything but last_event_at is a change of the message: it moves the change cursor (0033) and is
-- announced on nx_omni_poll. One transaction updates a row at most once.

CREATE TABLE IF NOT EXISTS omni_poll (
    organization_id  uuid        NOT NULL,
    conversation_id  uuid        NOT NULL,
    seq              bigint      NOT NULL,
    provider_poll_id bigint      NOT NULL,
    option_ids       bigint[]    NOT NULL DEFAULT '{}',
    option_texts     text[]      NOT NULL DEFAULT '{}',
    option_counts    int[]       NOT NULL DEFAULT '{}',
    option_chosen    boolean[]   NOT NULL DEFAULT '{}',
    options_cut      boolean     NOT NULL DEFAULT false,
    is_multiple      boolean     NOT NULL DEFAULT false,
    is_anonymous     boolean     NOT NULL DEFAULT false,
    is_result_hidden boolean     NOT NULL DEFAULT false,
    is_own           boolean     NOT NULL DEFAULT false,
    is_closed        boolean     NOT NULL DEFAULT false,
    is_outdated      boolean     NOT NULL DEFAULT false,
    closes_at        timestamptz NULL,
    refreshed_at     timestamptz NULL,
    last_event_at    timestamptz NOT NULL,
    version          int         NOT NULL DEFAULT 0,
    PRIMARY KEY (organization_id, conversation_id, seq),
    UNIQUE (organization_id, conversation_id, provider_poll_id),
    FOREIGN KEY (organization_id, conversation_id, seq)
        REFERENCES omni_message (organization_id, conversation_id, seq) ON DELETE CASCADE,
    CONSTRAINT ck_omni_poll_options CHECK (
        cardinality(option_ids) <= 50
        AND cardinality(option_texts) = cardinality(option_ids)
        AND cardinality(option_counts) = cardinality(option_ids)
        AND cardinality(option_chosen) = cardinality(option_ids))
);

ALTER TABLE omni_poll ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_poll FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_poll_organization_isolation ON omni_poll;
CREATE POLICY nx_omni_poll_organization_isolation ON omni_poll
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON omni_poll TO nx_app;

DROP TRIGGER IF EXISTS trg_omni_poll_change ON omni_poll;
CREATE CONSTRAINT TRIGGER trg_omni_poll_change
    AFTER UPDATE ON omni_poll
    DEFERRABLE INITIALLY DEFERRED
    FOR EACH ROW
    WHEN ((to_jsonb(OLD) - 'last_event_at') IS DISTINCT FROM (to_jsonb(NEW) - 'last_event_at'))
    EXECUTE FUNCTION nx_omni_stamp_message_change();

CREATE OR REPLACE FUNCTION nx_omni_notify_poll() RETURNS trigger
    LANGUAGE plpgsql AS $$
BEGIN
    PERFORM pg_notify('nx_omni_poll', NEW.organization_id::text || ':' || NEW.conversation_id::text || ':' || NEW.seq::text);
    RETURN NULL;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_poll_notify ON omni_poll;
CREATE TRIGGER trg_omni_poll_notify
    AFTER UPDATE ON omni_poll
    FOR EACH ROW
    WHEN ((to_jsonb(OLD) - 'last_event_at') IS DISTINCT FROM (to_jsonb(NEW) - 'last_event_at'))
    EXECUTE FUNCTION nx_omni_notify_poll();
