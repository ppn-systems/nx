-- Migration 0002: Internal Chat Core (rooms, memberships, messages, inline quote-replies, mentions, notification outbox, RLS)

CREATE TABLE IF NOT EXISTS room (
    organization_id uuid NOT NULL,
    id              uuid NOT NULL,
    kind            smallint NOT NULL,         -- 1 direct, 2 public_channel, 3 private_channel
    name            text,                      -- NULL for direct rooms
    topic           text,
    dm_low          uuid,
    dm_high         uuid,
    last_seq        bigint NOT NULL DEFAULT 0,
    meta_ver        integer NOT NULL DEFAULT 1,
    member_count    integer NOT NULL DEFAULT 0,
    post_policy     smallint NOT NULL DEFAULT 0,
    managed_source  text,
    legal_hold      boolean NOT NULL DEFAULT false,
    created_by      uuid NOT NULL,
    created_at      timestamptz NOT NULL DEFAULT now(),
    archived_at     timestamptz,
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, created_by) REFERENCES member (organization_id, id),
    CHECK ((kind = 1) = (dm_low IS NOT NULL AND dm_high IS NOT NULL)),
    CHECK (dm_low IS NULL OR dm_low <= dm_high)
) WITH (fillfactor = 70);

CREATE UNIQUE INDEX IF NOT EXISTS ux_room_dm
    ON room (organization_id, dm_low, dm_high)
    WHERE kind = 1;

CREATE INDEX IF NOT EXISTS ix_room_org_kind
    ON room (organization_id, kind)
    WHERE archived_at IS NULL;

CREATE TABLE IF NOT EXISTS room_member (
    organization_id uuid NOT NULL,
    room_id         uuid NOT NULL,
    member_id       uuid NOT NULL,
    role            smallint NOT NULL DEFAULT 1, -- 1 member, 2 moderator, 3 owner
    joined_at       timestamptz NOT NULL DEFAULT now(),
    joined_seq      bigint NOT NULL DEFAULT 0,
    last_read_seq   bigint NOT NULL DEFAULT 0,
    mention_count   integer NOT NULL DEFAULT 0,
    notify_level    smallint NOT NULL DEFAULT 0, -- 0 default, 1 all, 2 mentions, 3 none
    muted_until     timestamptz,
    PRIMARY KEY (organization_id, room_id, member_id),
    FOREIGN KEY (organization_id, room_id) REFERENCES room (organization_id, id),
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id)
) WITH (fillfactor = 80);

CREATE INDEX IF NOT EXISTS ix_room_member_by_member
    ON room_member (organization_id, member_id)
    INCLUDE (room_id);

CREATE TABLE IF NOT EXISTS message (
    organization_id     uuid NOT NULL,
    id                  uuid NOT NULL,
    room_id             uuid NOT NULL,
    seq                 bigint NOT NULL,
    mod_seq             bigint NOT NULL,
    sender_id           uuid NOT NULL,
    client_msg_id       uuid,
    kind                smallint NOT NULL,     -- 0 user, 1 system
    reply_to_message_id uuid,                  -- inline quote-reply in the same room; NULL = top level
    body                text,
    mention_all         boolean NOT NULL DEFAULT false,
    attachment_count    smallint NOT NULL DEFAULT 0,
    edited_at           timestamptz,
    recalled_at         timestamptz,
    recalled_by         uuid,
    pinned_at           timestamptz,
    pinned_by           uuid,
    created_at          timestamptz NOT NULL DEFAULT now(),
    search_tsv          tsvector GENERATED ALWAYS AS
                            (to_tsvector('nx_vi'::regconfig, coalesce(body, ''))) STORED,
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, room_id) REFERENCES room (organization_id, id),
    FOREIGN KEY (organization_id, sender_id) REFERENCES member (organization_id, id),
    UNIQUE (organization_id, room_id, seq),
    UNIQUE (organization_id, room_id, id),
    FOREIGN KEY (organization_id, room_id, reply_to_message_id) REFERENCES message (organization_id, room_id, id),
    CHECK (mod_seq >= seq)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_message_idem
    ON message (organization_id, sender_id, client_msg_id)
    WHERE client_msg_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_message_sync
    ON message (organization_id, room_id, mod_seq);

CREATE INDEX IF NOT EXISTS ix_message_reply_to
    ON message (organization_id, room_id, reply_to_message_id)
    WHERE reply_to_message_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_message_pinned
    ON message (organization_id, room_id, seq)
    WHERE pinned_at IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_message_fts
    ON message USING gin (search_tsv);

CREATE INDEX IF NOT EXISTS ix_message_created
    ON message (organization_id, created_at);

CREATE TABLE IF NOT EXISTS message_mention (
    organization_id uuid NOT NULL,
    room_id         uuid NOT NULL,
    seq             bigint NOT NULL,
    member_id       uuid NOT NULL,
    created_at      timestamptz NOT NULL,
    PRIMARY KEY (organization_id, room_id, seq, member_id),
    FOREIGN KEY (organization_id, room_id, seq) REFERENCES message (organization_id, room_id, seq) ON DELETE CASCADE,
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_mention_inbox
    ON message_mention (organization_id, member_id, created_at DESC);

CREATE TABLE IF NOT EXISTS notification_outbox (
    organization_id uuid NOT NULL,
    id              uuid NOT NULL,
    member_id       uuid NOT NULL,
    room_id         uuid NOT NULL,
    seq             bigint NOT NULL,
    reason          smallint NOT NULL,         -- 1 dm, 2 direct_mention, 3 mention_all, 4 quote_reply, 5 channel_message
    attempts        smallint NOT NULL DEFAULT 0,
    due_at          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, room_id) REFERENCES room (organization_id, id),
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_notification_outbox_due
    ON notification_outbox (organization_id, due_at);

-- Enable and force Row-Level Security on all chat tenant tables.

ALTER TABLE room ENABLE ROW LEVEL SECURITY;
ALTER TABLE room FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_room_org_isolation ON room;
CREATE POLICY nx_room_org_isolation ON room
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE room_member ENABLE ROW LEVEL SECURITY;
ALTER TABLE room_member FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_room_member_org_isolation ON room_member;
CREATE POLICY nx_room_member_org_isolation ON room_member
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE message ENABLE ROW LEVEL SECURITY;
ALTER TABLE message FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_message_org_isolation ON message;
CREATE POLICY nx_message_org_isolation ON message
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE message_mention ENABLE ROW LEVEL SECURITY;
ALTER TABLE message_mention FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_message_mention_org_isolation ON message_mention;
CREATE POLICY nx_message_mention_org_isolation ON message_mention
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE notification_outbox ENABLE ROW LEVEL SECURITY;
ALTER TABLE notification_outbox FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_notification_outbox_org_isolation ON notification_outbox;
CREATE POLICY nx_notification_outbox_org_isolation ON notification_outbox
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

GRANT SELECT, INSERT, UPDATE, DELETE ON room, room_member, message, message_mention, notification_outbox TO nx_app;
