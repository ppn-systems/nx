-- Migration 0006: Intra-Organization Contacts, Friend Requests, Group Invitations, and Stranger DM Privacy

-- 1. Member privacy flag for direct messages from non-friend colleagues
ALTER TABLE member ADD COLUMN IF NOT EXISTS allow_stranger_messages boolean NOT NULL DEFAULT true;

-- 2. Canonical intra-organization friendship pairs
CREATE TABLE IF NOT EXISTS friendship (
    organization_id     uuid NOT NULL,
    member_low_id       uuid NOT NULL,
    member_high_id      uuid NOT NULL,
    created_at          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, member_low_id, member_high_id),
    CONSTRAINT ck_friendship_canonical CHECK (member_low_id < member_high_id),
    FOREIGN KEY (organization_id, member_low_id) REFERENCES member (organization_id, id) ON DELETE CASCADE,
    FOREIGN KEY (organization_id, member_high_id) REFERENCES member (organization_id, id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS ix_friendship_org_high
    ON friendship (organization_id, member_high_id, member_low_id);

ALTER TABLE friendship ENABLE ROW LEVEL SECURITY;
ALTER TABLE friendship FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_friendship_org_isolation ON friendship;
CREATE POLICY nx_friendship_org_isolation ON friendship
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

GRANT SELECT, INSERT, UPDATE, DELETE ON friendship TO nx_app;

-- 3. Intra-organization friend requests
CREATE TABLE IF NOT EXISTS friend_request (
    organization_id     uuid NOT NULL,
    id                  uuid NOT NULL,
    sender_id           uuid NOT NULL,
    recipient_id        uuid NOT NULL,
    greeting            text NOT NULL DEFAULT '',
    source              text NOT NULL DEFAULT '',
    status              smallint NOT NULL DEFAULT 1, -- 1 pending, 2 accepted, 3 rejected, 4 cancelled
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id),
    CONSTRAINT ck_friend_request_distinct CHECK (sender_id <> recipient_id),
    FOREIGN KEY (organization_id, sender_id) REFERENCES member (organization_id, id) ON DELETE CASCADE,
    FOREIGN KEY (organization_id, recipient_id) REFERENCES member (organization_id, id) ON DELETE CASCADE
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_friend_request_pending_pair
    ON friend_request (organization_id, LEAST(sender_id, recipient_id), GREATEST(sender_id, recipient_id))
    WHERE status = 1;

CREATE INDEX IF NOT EXISTS ix_friend_request_recipient_pending
    ON friend_request (organization_id, recipient_id, created_at DESC)
    WHERE status = 1;

CREATE INDEX IF NOT EXISTS ix_friend_request_sender_pending
    ON friend_request (organization_id, sender_id, created_at DESC)
    WHERE status = 1;

ALTER TABLE friend_request ENABLE ROW LEVEL SECURITY;
ALTER TABLE friend_request FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_friend_request_org_isolation ON friend_request;
CREATE POLICY nx_friend_request_org_isolation ON friend_request
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

GRANT SELECT, INSERT, UPDATE, DELETE ON friend_request TO nx_app;

-- 4. Group / channel invitations
CREATE TABLE IF NOT EXISTS room_invitation (
    organization_id     uuid NOT NULL,
    id                  uuid NOT NULL,
    room_id             uuid NOT NULL,
    inviter_id          uuid NOT NULL,
    invitee_id          uuid NOT NULL,
    status              smallint NOT NULL DEFAULT 1, -- 1 pending, 2 accepted, 3 rejected, 4 cancelled
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, room_id) REFERENCES room (organization_id, id) ON DELETE CASCADE,
    FOREIGN KEY (organization_id, inviter_id) REFERENCES member (organization_id, id) ON DELETE CASCADE,
    FOREIGN KEY (organization_id, invitee_id) REFERENCES member (organization_id, id) ON DELETE CASCADE
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_room_invitation_pending
    ON room_invitation (organization_id, room_id, invitee_id)
    WHERE status = 1;

CREATE INDEX IF NOT EXISTS ix_room_invitation_invitee_pending
    ON room_invitation (organization_id, invitee_id, created_at DESC)
    WHERE status = 1;

ALTER TABLE room_invitation ENABLE ROW LEVEL SECURITY;
ALTER TABLE room_invitation FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_room_invitation_org_isolation ON room_invitation;
CREATE POLICY nx_room_invitation_org_isolation ON room_invitation
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

GRANT SELECT, INSERT, UPDATE, DELETE ON room_invitation TO nx_app;
