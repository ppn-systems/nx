-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Votes, ends and creates of the polls of channel groups (prompt 751): a ledger of ids, kinds, statuses and times, never a
-- question, an option or a choice. A row's id is also its connector command's. The members who created a poll from Nx and who
-- last voted from Nx are kept beside the poll.
-- kind: 1 vote, 2 end, 3 create. status: 0 pending, 1 done, 2 refused, 3 blocked, 4 unknown, 5 expired, 6 not started,
-- 7 changed.
-- Additive: a new table and three nullable columns. Restore: the older release ignores them, so nothing is undone.
CREATE TABLE IF NOT EXISTS omni_poll_action (
    organization_id        uuid        NOT NULL,
    id                     uuid        NOT NULL,
    channel_account_id     uuid        NOT NULL,
    conversation_id        uuid        NOT NULL,
    poll_seq               bigint      NULL,
    client_request_id      uuid        NOT NULL,
    kind                   smallint    NOT NULL,
    status                 smallint    NOT NULL,
    requested_by_member_id uuid        NOT NULL,
    provider_poll_id       bigint      NULL,
    started_at             timestamptz NULL,
    created_at             timestamptz NOT NULL,
    updated_at             timestamptz NOT NULL,
    PRIMARY KEY (organization_id, id),
    UNIQUE (organization_id, requested_by_member_id, client_request_id),
    FOREIGN KEY (organization_id, channel_account_id) REFERENCES omni_channel_account (organization_id, id),
    FOREIGN KEY (organization_id, conversation_id) REFERENCES omni_conversation (organization_id, id),
    FOREIGN KEY (organization_id, requested_by_member_id) REFERENCES member (organization_id, id),
    CONSTRAINT ck_omni_poll_action_kind CHECK (kind BETWEEN 1 AND 3),
    CONSTRAINT ck_omni_poll_action_status CHECK (status BETWEEN 0 AND 7),
    CONSTRAINT ck_omni_poll_action_poll CHECK ((kind = 3) = (poll_seq IS NULL))
);

-- One vote or end at a time per poll, and one create at a time per group.
CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_poll_action_pending_poll
    ON omni_poll_action (organization_id, conversation_id, poll_seq) WHERE status = 0 AND kind <> 3;
CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_poll_action_pending_create
    ON omni_poll_action (organization_id, conversation_id) WHERE status = 0 AND kind = 3;

CREATE INDEX IF NOT EXISTS ix_omni_poll_action_account_window
    ON omni_poll_action (organization_id, channel_account_id, created_at);
CREATE INDEX IF NOT EXISTS ix_omni_poll_action_pending
    ON omni_poll_action (organization_id, created_at) WHERE status = 0;
CREATE INDEX IF NOT EXISTS ix_omni_poll_action_age
    ON omni_poll_action (organization_id, created_at);
CREATE INDEX IF NOT EXISTS ix_omni_poll_action_created_poll
    ON omni_poll_action (organization_id, conversation_id, provider_poll_id) WHERE provider_poll_id IS NOT NULL;

ALTER TABLE omni_poll_action ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_poll_action FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_poll_action_organization_isolation ON omni_poll_action;
CREATE POLICY nx_omni_poll_action_organization_isolation ON omni_poll_action
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON omni_poll_action TO nx_app;

ALTER TABLE omni_poll
    ADD COLUMN IF NOT EXISTS created_by_member_id uuid NULL,
    ADD COLUMN IF NOT EXISTS last_vote_member_id uuid NULL,
    ADD COLUMN IF NOT EXISTS last_vote_at timestamptz NULL;
