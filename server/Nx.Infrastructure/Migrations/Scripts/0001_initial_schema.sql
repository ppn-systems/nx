-- Baseline Schema 0001: Nx v1 PostgreSQL Schema (Identity, 2-Tier RBAC, Chat, Labels, S3 Storage Metadata, Room Board, Contacts, and Forced RLS)

CREATE EXTENSION IF NOT EXISTS unaccent;
CREATE EXTENSION IF NOT EXISTS pg_trgm;

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_ts_config WHERE cfgname = 'nx_vi') THEN
        CREATE TEXT SEARCH CONFIGURATION nx_vi (COPY = pg_catalog.simple);
        ALTER TEXT SEARCH CONFIGURATION nx_vi
            ALTER MAPPING FOR asciiword, asciihword, hword_asciipart, word, hword, hword_part
            WITH unaccent, simple;
    END IF;
END
$$;

CREATE OR REPLACE FUNCTION nx_unaccent(text) RETURNS text
    LANGUAGE sql IMMUTABLE PARALLEL SAFE STRICT
    RETURN public.unaccent('public.unaccent'::regdictionary, $1);

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_app') THEN
        CREATE ROLE nx_app NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOBYPASSRLS;
    END IF;
END
$$;

GRANT USAGE ON SCHEMA public TO nx_app;
GRANT EXECUTE ON FUNCTION nx_unaccent(text) TO nx_app;

-- ============================================================================
-- 1. Global Pre-Auth / Token Lookup Tables (Allowlisted outside tenant RLS)
-- ============================================================================

CREATE TABLE IF NOT EXISTS organization (
    id                  uuid PRIMARY KEY,
    slug                text NOT NULL UNIQUE,
    name                text NOT NULL,
    status              smallint NOT NULL,
    home_websocket_url  text,
    permission_epoch    integer NOT NULL DEFAULT 1,
    created_at          timestamptz NOT NULL DEFAULT now()
);

-- ============================================================================
-- 2. Identity, Profiles, Device Sessions, 2-Tier RBAC, and Audit Log
-- ============================================================================

CREATE TABLE IF NOT EXISTS member (
    organization_id         uuid NOT NULL REFERENCES organization(id),
    id                      uuid NOT NULL,
    display_name            text NOT NULL,
    name_search             text GENERATED ALWAYS AS (lower(nx_unaccent(display_name))) STORED,
    email_normalized        text,
    password_hash           text,
    must_change_password    boolean NOT NULL DEFAULT false,
    organization_role       smallint NOT NULL,
    capabilities            integer NOT NULL DEFAULT 0,
    permission_epoch        integer NOT NULL DEFAULT 1,
    status                  smallint NOT NULL,
    avatar_object_id        uuid NULL,
    cover_object_id         uuid NULL,
    bio_description         text NOT NULL DEFAULT '',
    gender                  smallint NOT NULL DEFAULT 0,
    birth_day               smallint NOT NULL DEFAULT 0,
    birth_month             smallint NOT NULL DEFAULT 0,
    birth_year              smallint NOT NULL DEFAULT 0,
    phone_number            text NOT NULL DEFAULT '',
    allow_stranger_messages boolean NOT NULL DEFAULT true,
    last_seen_at            timestamptz,
    created_at              timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_member_name_trgm ON member USING gin (name_search gin_trgm_ops);
CREATE INDEX IF NOT EXISTS ix_member_org ON member (organization_id, status);
CREATE UNIQUE INDEX IF NOT EXISTS ux_member_org_email
    ON member (organization_id, email_normalized)
    WHERE email_normalized IS NOT NULL;

CREATE TABLE IF NOT EXISTS organization_role (
    organization_id uuid NOT NULL REFERENCES organization(id),
    id              uuid NOT NULL,
    slug            text NOT NULL,
    display_name    text NOT NULL,
    priority        smallint NOT NULL,
    authority_tier  smallint NOT NULL,
    is_system       boolean NOT NULL DEFAULT false,
    permissions     text[] NOT NULL DEFAULT '{}',
    inherits        text[] NOT NULL DEFAULT '{}',
    created_at      timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id),
    UNIQUE (organization_id, slug)
);

CREATE TABLE IF NOT EXISTS member_role (
    organization_id uuid NOT NULL,
    member_id       uuid NOT NULL,
    role_id         uuid NOT NULL,
    assigned_at     timestamptz NOT NULL DEFAULT now(),
    expires_at      timestamptz NULL,
    PRIMARY KEY (organization_id, member_id, role_id),
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id) ON DELETE CASCADE,
    FOREIGN KEY (organization_id, role_id) REFERENCES organization_role (organization_id, id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS ix_member_role_lookup ON member_role (organization_id, member_id);
CREATE INDEX IF NOT EXISTS ix_member_role_by_role ON member_role (organization_id, role_id);

CREATE TABLE IF NOT EXISTS device_session (
    organization_id     uuid NOT NULL,
    id                  uuid NOT NULL,
    member_id           uuid NOT NULL,
    device_id           uuid NOT NULL,
    device_name         text NOT NULL,
    token_hash          bytea NOT NULL,
    prev_token_hash     bytea,
    prev_valid_until    timestamptz,
    retired_hash_1      bytea,
    retired_hash_2      bytea,
    retired_hash_3      bytea,
    created_at          timestamptz NOT NULL DEFAULT now(),
    last_seen_at        timestamptz NOT NULL DEFAULT now(),
    idle_expires_at     timestamptz NOT NULL,
    absolute_expires_at timestamptz NOT NULL,
    revoked_at          timestamptz,
    revoke_reason       smallint,
    revocation_epoch    integer NOT NULL DEFAULT 1,
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_device_session_member_device
    ON device_session (organization_id, member_id, device_id)
    WHERE revoked_at IS NULL;

CREATE TABLE IF NOT EXISTS device_session_token_lookup (
    token_hash      bytea PRIMARY KEY,
    organization_id uuid NOT NULL,
    session_id      uuid NOT NULL,
    FOREIGN KEY (organization_id, session_id) REFERENCES device_session (organization_id, id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS ix_device_session_token_lookup_session
    ON device_session_token_lookup (organization_id, session_id);

CREATE TABLE IF NOT EXISTS audit_log (
    organization_id     uuid NOT NULL,
    id                  uuid NOT NULL,
    actor_member_id     uuid,
    target_member_id    uuid,
    target_session_id   uuid,
    action              smallint NOT NULL,
    detail_json         jsonb,
    created_at          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_audit_log_org_at ON audit_log (organization_id, created_at DESC);

-- ============================================================================
-- 3. Internal Chat Core (Rooms, Memberships, Messages, Mentions, Outbox)
-- ============================================================================

CREATE TABLE IF NOT EXISTS room (
    organization_id             uuid NOT NULL,
    id                          uuid NOT NULL,
    kind                        smallint NOT NULL, -- 1 direct, 2 public_channel, 3 private_channel
    name                        text,              -- NULL for direct rooms
    topic                       text,
    avatar_object_id            uuid NULL,
    dm_low                      uuid,
    dm_high                     uuid,
    last_seq                    bigint NOT NULL DEFAULT 0,
    meta_ver                    integer NOT NULL DEFAULT 1,
    member_count                integer NOT NULL DEFAULT 0,
    post_policy                 smallint NOT NULL DEFAULT 0,
    member_permissions          integer NOT NULL DEFAULT 15,
    highlight_admin_messages    boolean NOT NULL DEFAULT true,
    allow_new_member_history    boolean NOT NULL DEFAULT true,
    disappearing_seconds        integer NOT NULL DEFAULT 0,
    managed_source              text,
    legal_hold                  boolean NOT NULL DEFAULT false,
    created_by                  uuid NOT NULL,
    created_at                  timestamptz NOT NULL DEFAULT now(),
    archived_at                 timestamptz,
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
    organization_id     uuid NOT NULL,
    room_id             uuid NOT NULL,
    member_id           uuid NOT NULL,
    role                smallint NOT NULL DEFAULT 1, -- 1 member, 2 moderator, 3 owner
    joined_at           timestamptz NOT NULL DEFAULT now(),
    joined_seq          bigint NOT NULL DEFAULT 0,
    last_read_seq       bigint NOT NULL DEFAULT 0,
    mention_count       integer NOT NULL DEFAULT 0,
    notify_level        smallint NOT NULL DEFAULT 0, -- 0 default, 1 all, 2 mentions, 3 none
    muted_until         timestamptz,
    is_pinned           boolean NOT NULL DEFAULT false,
    pinned_at           timestamptz NULL,
    is_hidden           boolean NOT NULL DEFAULT false,
    cleared_before_seq  bigint NOT NULL DEFAULT 0,
    PRIMARY KEY (organization_id, room_id, member_id),
    FOREIGN KEY (organization_id, room_id) REFERENCES room (organization_id, id),
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id)
) WITH (fillfactor = 80);

CREATE INDEX IF NOT EXISTS ix_room_member_by_member
    ON room_member (organization_id, member_id)
    INCLUDE (room_id);

CREATE TABLE IF NOT EXISTS message (
    organization_id         uuid NOT NULL,
    id                      uuid NOT NULL,
    room_id                 uuid NOT NULL,
    seq                     bigint NOT NULL,
    mod_seq                 bigint NOT NULL,
    sender_id               uuid NOT NULL,
    client_msg_id           uuid,
    kind                    smallint NOT NULL, -- 0 user, 1 system
    reply_to_message_id     uuid,              -- inline quote-reply in the same room; NULL = top level
    body                    text,
    mention_all             boolean NOT NULL DEFAULT false,
    attachment_count        smallint NOT NULL DEFAULT 0,
    attachment_object_id    uuid NULL,
    attachment_file_name    text NOT NULL DEFAULT '',
    attachment_content_type text NOT NULL DEFAULT '',
    attachment_size_bytes   bigint NOT NULL DEFAULT 0,
    attachment_width        integer NOT NULL DEFAULT 0,
    attachment_height       integer NOT NULL DEFAULT 0,
    edited_at               timestamptz,
    recalled_at             timestamptz,
    recalled_by             uuid,
    pinned_at               timestamptz,
    pinned_by               uuid,
    expires_at              timestamptz NULL,
    created_at              timestamptz NOT NULL DEFAULT now(),
    search_tsv              tsvector GENERATED ALWAYS AS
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

CREATE INDEX IF NOT EXISTS ix_message_expires
    ON message (organization_id, room_id, expires_at)
    WHERE expires_at IS NOT NULL;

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
    reason          smallint NOT NULL, -- 1 dm, 2 direct_mention, 3 mention_all, 4 quote_reply, 5 channel_message
    attempts        smallint NOT NULL DEFAULT 0,
    due_at          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, room_id) REFERENCES room (organization_id, id),
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_notification_outbox_due
    ON notification_outbox (organization_id, due_at);

-- ============================================================================
-- 4. Conversation Labels, S3 Storage Metadata, Room Board, and Contacts
-- ============================================================================

CREATE TABLE IF NOT EXISTS conversation_label (
    organization_id uuid NOT NULL,
    member_id       uuid NOT NULL,
    id              uuid NOT NULL,
    name            text NOT NULL,
    color_index     smallint NOT NULL DEFAULT 0,
    sort_order      integer NOT NULL DEFAULT 0,
    updated_at      timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id),
    UNIQUE (organization_id, member_id, id),
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id) ON DELETE CASCADE,
    CHECK (color_index BETWEEN 0 AND 7),
    CHECK (sort_order >= 0)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_conversation_label_name
    ON conversation_label (organization_id, member_id, lower(name));

CREATE INDEX IF NOT EXISTS ix_conversation_label_member_sort
    ON conversation_label (organization_id, member_id, sort_order, name);

CREATE TABLE IF NOT EXISTS conversation_room_label (
    organization_id uuid NOT NULL,
    member_id       uuid NOT NULL,
    label_id        uuid NOT NULL,
    room_id         uuid NOT NULL,
    assigned_at     timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, member_id, label_id, room_id),
    FOREIGN KEY (organization_id, member_id, label_id) REFERENCES conversation_label (organization_id, member_id, id) ON DELETE CASCADE,
    FOREIGN KEY (organization_id, room_id, member_id) REFERENCES room_member (organization_id, room_id, member_id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS ix_conversation_room_label_by_room
    ON conversation_room_label (organization_id, member_id, room_id);

CREATE TABLE IF NOT EXISTS storage_object (
    organization_id     uuid NOT NULL,
    id                  uuid NOT NULL,
    uploader_id         uuid NOT NULL,
    room_id             uuid NULL,
    purpose             smallint NOT NULL,
    object_key          text NOT NULL,
    original_file_name  text NOT NULL,
    content_type        text NOT NULL,
    size_bytes          bigint NOT NULL,
    image_width         integer NOT NULL DEFAULT 0,
    image_height        integer NOT NULL DEFAULT 0,
    status              smallint NOT NULL DEFAULT 1, -- 1 pending, 2 committed
    created_at          timestamptz NOT NULL DEFAULT now(),
    committed_at        timestamptz NULL,
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, uploader_id) REFERENCES member (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_storage_object_org_uploader
    ON storage_object (organization_id, uploader_id, created_at DESC);

CREATE TABLE IF NOT EXISTS room_board_item (
    organization_id uuid NOT NULL,
    id              uuid NOT NULL,
    room_id         uuid NOT NULL,
    author_id       uuid NOT NULL,
    kind            smallint NOT NULL, -- 1 note, 2 reminder
    title           text NOT NULL,
    content         text NOT NULL DEFAULT '',
    due_at          timestamptz NULL,
    is_pinned       boolean NOT NULL DEFAULT false,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, room_id) REFERENCES room (organization_id, id) ON DELETE CASCADE,
    FOREIGN KEY (organization_id, author_id) REFERENCES member (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_room_board_item_room
    ON room_board_item (organization_id, room_id, is_pinned DESC, updated_at DESC);

CREATE TABLE IF NOT EXISTS friendship (
    organization_id uuid NOT NULL,
    member_low_id   uuid NOT NULL,
    member_high_id  uuid NOT NULL,
    created_at      timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, member_low_id, member_high_id),
    CONSTRAINT ck_friendship_canonical CHECK (member_low_id < member_high_id),
    FOREIGN KEY (organization_id, member_low_id) REFERENCES member (organization_id, id) ON DELETE CASCADE,
    FOREIGN KEY (organization_id, member_high_id) REFERENCES member (organization_id, id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS ix_friendship_org_high
    ON friendship (organization_id, member_high_id, member_low_id);

CREATE TABLE IF NOT EXISTS friend_request (
    organization_id uuid NOT NULL,
    id              uuid NOT NULL,
    sender_id       uuid NOT NULL,
    recipient_id    uuid NOT NULL,
    greeting        text NOT NULL DEFAULT '',
    source          text NOT NULL DEFAULT '',
    status          smallint NOT NULL DEFAULT 1, -- 1 pending, 2 accepted, 3 rejected, 4 cancelled
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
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

CREATE TABLE IF NOT EXISTS room_invitation (
    organization_id uuid NOT NULL,
    id              uuid NOT NULL,
    room_id         uuid NOT NULL,
    inviter_id      uuid NOT NULL,
    invitee_id      uuid NOT NULL,
    status          smallint NOT NULL DEFAULT 1, -- 1 pending, 2 accepted, 3 rejected, 4 cancelled
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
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

-- ============================================================================
-- 5. Forced Row-Level Security (Fail-closed when nx.organization_id is unset)
-- ============================================================================

ALTER TABLE member ENABLE ROW LEVEL SECURITY;
ALTER TABLE member FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_member_org_isolation ON member;
CREATE POLICY nx_member_org_isolation ON member
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE organization_role ENABLE ROW LEVEL SECURITY;
ALTER TABLE organization_role FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_organization_role_org_isolation ON organization_role;
CREATE POLICY nx_organization_role_org_isolation ON organization_role
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE member_role ENABLE ROW LEVEL SECURITY;
ALTER TABLE member_role FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_member_role_org_isolation ON member_role;
CREATE POLICY nx_member_role_org_isolation ON member_role
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE device_session ENABLE ROW LEVEL SECURITY;
ALTER TABLE device_session FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_device_session_org_isolation ON device_session;
CREATE POLICY nx_device_session_org_isolation ON device_session
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE audit_log ENABLE ROW LEVEL SECURITY;
ALTER TABLE audit_log FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_audit_log_org_isolation ON audit_log;
-- audit_log is append-only for nx_app (SELECT, INSERT only). The policy resolves the tenant GUC with
-- missing_ok so that a statement without organization context still fails closed (NULL -> no rows) and
-- reaches the privilege check (SQLSTATE 42501) instead of failing earlier with 42704 during planning.
CREATE POLICY nx_audit_log_org_isolation ON audit_log
    FOR ALL TO PUBLIC
    USING (organization_id = NULLIF(current_setting('nx.organization_id', true), '')::uuid)
    WITH CHECK (organization_id = NULLIF(current_setting('nx.organization_id', true), '')::uuid);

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

ALTER TABLE conversation_label ENABLE ROW LEVEL SECURITY;
ALTER TABLE conversation_label FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_conversation_label_org_isolation ON conversation_label;
CREATE POLICY nx_conversation_label_org_isolation ON conversation_label
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE conversation_room_label ENABLE ROW LEVEL SECURITY;
ALTER TABLE conversation_room_label FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_conversation_room_label_org_isolation ON conversation_room_label;
CREATE POLICY nx_conversation_room_label_org_isolation ON conversation_room_label
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE storage_object ENABLE ROW LEVEL SECURITY;
ALTER TABLE storage_object FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_storage_object_org_isolation ON storage_object;
CREATE POLICY nx_storage_object_org_isolation ON storage_object
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE room_board_item ENABLE ROW LEVEL SECURITY;
ALTER TABLE room_board_item FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_room_board_item_org_isolation ON room_board_item;
CREATE POLICY nx_room_board_item_org_isolation ON room_board_item
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE friendship ENABLE ROW LEVEL SECURITY;
ALTER TABLE friendship FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_friendship_org_isolation ON friendship;
CREATE POLICY nx_friendship_org_isolation ON friendship
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE friend_request ENABLE ROW LEVEL SECURITY;
ALTER TABLE friend_request FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_friend_request_org_isolation ON friend_request;
CREATE POLICY nx_friend_request_org_isolation ON friend_request
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE room_invitation ENABLE ROW LEVEL SECURITY;
ALTER TABLE room_invitation FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_room_invitation_org_isolation ON room_invitation;
CREATE POLICY nx_room_invitation_org_isolation ON room_invitation
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

-- ============================================================================
-- 6. Runtime Application Role Grants
-- ============================================================================

GRANT SELECT, INSERT, UPDATE, DELETE ON
    organization,
    device_session_token_lookup,
    member,
    organization_role,
    member_role,
    device_session,
    room,
    room_member,
    message,
    message_mention,
    notification_outbox,
    conversation_label,
    conversation_room_label,
    storage_object,
    room_board_item,
    friendship,
    friend_request,
    room_invitation
TO nx_app;

GRANT SELECT, INSERT ON audit_log TO nx_app;
