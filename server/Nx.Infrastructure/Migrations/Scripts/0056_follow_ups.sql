-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- The next task of an agent about a customer. A contact has at most one open row; finished and replaced rows are kept.

CREATE TABLE IF NOT EXISTS omni_follow_up (
    organization_id         uuid        NOT NULL,
    id                      uuid        NOT NULL,
    contact_id              uuid        NOT NULL,
    conversation_id         uuid        NOT NULL,
    kind                    smallint    NOT NULL CHECK (kind BETWEEN 1 AND 4),
    note                    text        NOT NULL CHECK (char_length(note) <= 200),
    due_at                  timestamptz NOT NULL,
    member_id               uuid        NOT NULL,
    created_by_member_id    uuid        NOT NULL,
    created_at              timestamptz NOT NULL,
    version                 integer     NOT NULL DEFAULT 1,
    fired_at                timestamptz NULL,
    done_at                 timestamptz NULL,
    done_by_member_id       uuid        NULL,
    cancelled_at            timestamptz NULL,
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, contact_id) REFERENCES omni_contact (organization_id, id),
    FOREIGN KEY (organization_id, conversation_id) REFERENCES omni_conversation (organization_id, id) ON DELETE CASCADE,
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id),
    FOREIGN KEY (organization_id, created_by_member_id) REFERENCES member (organization_id, id),
    FOREIGN KEY (organization_id, done_by_member_id) REFERENCES member (organization_id, id),
    CHECK ((done_at IS NULL) = (done_by_member_id IS NULL)),
    CHECK (done_at IS NULL OR cancelled_at IS NULL)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_follow_up_open
    ON omni_follow_up (organization_id, contact_id)
    WHERE done_at IS NULL AND cancelled_at IS NULL;

CREATE INDEX IF NOT EXISTS ix_omni_follow_up_due
    ON omni_follow_up (organization_id, due_at, id)
    WHERE done_at IS NULL AND cancelled_at IS NULL AND fired_at IS NULL;

CREATE INDEX IF NOT EXISTS ix_omni_follow_up_contact
    ON omni_follow_up (organization_id, contact_id, done_at DESC, id DESC);

ALTER TABLE omni_follow_up ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_follow_up FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_follow_up_organization_isolation ON omni_follow_up;
CREATE POLICY nx_omni_follow_up_organization_isolation ON omni_follow_up
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON omni_follow_up TO nx_app;
