-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Polls. A poll is a user message whose body is the question, plus these two rows.
-- option_mask has one bit per option, bit 0 for the first; counts are always computed from the votes.

CREATE TABLE IF NOT EXISTS poll (
    organization_id     uuid        NOT NULL,
    room_id             uuid        NOT NULL,
    message_id          uuid        NOT NULL,
    options             text[]      NOT NULL CHECK (cardinality(options) BETWEEN 2 AND 10),
    multiple            boolean     NOT NULL,
    anonymous           boolean     NOT NULL,
    closes_at           timestamptz NULL,
    closed_at           timestamptz NULL,
    closed_by           uuid        NULL,
    version             bigint      NOT NULL,
    PRIMARY KEY (organization_id, message_id),
    FOREIGN KEY (organization_id, room_id, message_id) REFERENCES message (organization_id, room_id, id) ON DELETE CASCADE,
    FOREIGN KEY (organization_id, closed_by) REFERENCES member (organization_id, id)
);

ALTER TABLE poll ENABLE ROW LEVEL SECURITY;
ALTER TABLE poll FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_poll_organization_isolation ON poll;
CREATE POLICY nx_poll_organization_isolation ON poll
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON poll TO nx_app;

CREATE TABLE IF NOT EXISTS poll_vote (
    organization_id     uuid        NOT NULL,
    message_id          uuid        NOT NULL,
    member_id           uuid        NOT NULL,
    option_mask         integer     NOT NULL CHECK (option_mask > 0),
    voted_at            timestamptz NOT NULL,
    PRIMARY KEY (organization_id, message_id, member_id),
    FOREIGN KEY (organization_id, message_id) REFERENCES poll (organization_id, message_id) ON DELETE CASCADE,
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_poll_vote_member ON poll_vote (organization_id, member_id);

ALTER TABLE poll_vote ENABLE ROW LEVEL SECURITY;
ALTER TABLE poll_vote FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_poll_vote_organization_isolation ON poll_vote;
CREATE POLICY nx_poll_vote_organization_isolation ON poll_vote
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON poll_vote TO nx_app;
