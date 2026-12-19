-- Baseline schema: the squash of the 13 pre-release scripts (prompt 87).
-- Next migration is 0002_<slug>.sql (four digits, strictly increasing, one concern per file, forward-only,
-- idempotent, DDL only unless the owner approves DML). Never edit this file or any recorded script: the runner
-- compares Keccak-256 checksums and refuses a changed script.
-- Tenant tables use forced RLS keyed on nx.organization_id and fail closed when it is unset.
-- NOTIFY payloads carry ids only, never names, phone numbers or message text.

-- ============================================================================
-- 1. Platform: extensions, search configuration, runtime role
-- ============================================================================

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
-- 2. Identity, profiles, device sessions, 2-tier RBAC and audit log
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
    target_kind         smallint NOT NULL DEFAULT 0,
    target_id           uuid,
    PRIMARY KEY (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_audit_log_org_at ON audit_log (organization_id, created_at DESC);
CREATE INDEX IF NOT EXISTS ix_audit_log_actor
    ON audit_log (organization_id, actor_member_id, id DESC);
CREATE INDEX IF NOT EXISTS ix_audit_log_action
    ON audit_log (organization_id, action, id DESC);
CREATE INDEX IF NOT EXISTS ix_audit_log_target_member
    ON audit_log (organization_id, target_member_id, id DESC);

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

GRANT SELECT, INSERT, UPDATE, DELETE ON
    organization,
    device_session_token_lookup,
    member,
    organization_role,
    member_role,
    device_session
TO nx_app;

GRANT SELECT, INSERT ON audit_log TO nx_app;

-- ============================================================================
-- 3. Internal chat core: rooms, memberships, messages, mentions, outbox, labels, board, social graph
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
    state           smallint NOT NULL DEFAULT 1, -- 1 pending, 2 sending, 3 sent, 4 failed, 5 no_device
    claimed_at      timestamptz NULL,
    sent_at         timestamptz NULL,
    last_error      text NOT NULL DEFAULT '',
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, room_id) REFERENCES room (organization_id, id),
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_notification_outbox_due
    ON notification_outbox (organization_id, due_at);

CREATE INDEX IF NOT EXISTS ix_notification_outbox_pending
    ON notification_outbox (organization_id, due_at)
    WHERE state = 1;

CREATE INDEX IF NOT EXISTS ix_notification_outbox_sending
    ON notification_outbox (organization_id, claimed_at)
    WHERE state = 2;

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

GRANT SELECT, INSERT, UPDATE, DELETE ON
    room,
    room_member,
    message,
    message_mention,
    notification_outbox,
    conversation_label,
    conversation_room_label,
    room_board_item,
    friendship,
    friend_request,
    room_invitation
TO nx_app;

-- ============================================================================
-- 4. Storage metadata (private S3 objects)
-- ============================================================================

CREATE TABLE IF NOT EXISTS storage_object (
    organization_id     uuid NOT NULL,
    id                  uuid NOT NULL,
    uploader_id         uuid NULL, -- NULL only for satellite-created OmniMedia objects (purpose 5)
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
    FOREIGN KEY (organization_id, uploader_id) REFERENCES member (organization_id, id),
    CONSTRAINT ck_storage_object_uploader_required CHECK (uploader_id IS NOT NULL OR purpose = 5)
);

CREATE INDEX IF NOT EXISTS ix_storage_object_org_uploader
    ON storage_object (organization_id, uploader_id, created_at DESC);

ALTER TABLE storage_object ENABLE ROW LEVEL SECURITY;
ALTER TABLE storage_object FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_storage_object_org_isolation ON storage_object;
CREATE POLICY nx_storage_object_org_isolation ON storage_object
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

GRANT SELECT, INSERT, UPDATE, DELETE ON storage_object TO nx_app;

-- ============================================================================
-- 5. Push delivery (Nx.FCM satellite): device registry and NOTIFY (ids only, never content)
-- ============================================================================

-- provider: 1 fcm, 2 apns, 3 wns
-- platform: 1 android, 2 ios, 3 macos, 4 windows
CREATE TABLE IF NOT EXISTS push_device (
    organization_id   uuid NOT NULL REFERENCES organization(id),
    id                uuid NOT NULL,
    member_id         uuid NOT NULL,
    device_session_id uuid NULL,
    provider          smallint NOT NULL,
    platform          smallint NOT NULL,
    token             text NOT NULL,
    app_id            text NOT NULL DEFAULT '',
    locale            text NOT NULL DEFAULT 'vi-VN',
    created_at        timestamptz NOT NULL DEFAULT now(),
    updated_at        timestamptz NOT NULL DEFAULT now(),
    last_success_at   timestamptz NULL,
    invalidated_at    timestamptz NULL,
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_push_device_token
    ON push_device (organization_id, provider, token);

CREATE INDEX IF NOT EXISTS ix_push_device_member_active
    ON push_device (organization_id, member_id)
    WHERE invalidated_at IS NULL;

CREATE OR REPLACE FUNCTION nx_notify_push() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    PERFORM pg_notify('nx_push', NEW.organization_id::text || ':' || NEW.id::text);
    RETURN NEW;
END;
$$;

DROP TRIGGER IF EXISTS trg_notification_outbox_notify ON notification_outbox;
CREATE TRIGGER trg_notification_outbox_notify
    AFTER INSERT ON notification_outbox
    FOR EACH ROW EXECUTE FUNCTION nx_notify_push();

ALTER TABLE push_device ENABLE ROW LEVEL SECURITY;
ALTER TABLE push_device FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_push_device_org_isolation ON push_device;
CREATE POLICY nx_push_device_org_isolation ON push_device
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

GRANT SELECT, INSERT, UPDATE, DELETE ON push_device TO nx_app;

-- ============================================================================
-- 6. Omnichannel core: Zalo personal + Facebook Page Messenger
-- ============================================================================

-- Global registry (no RLS, no PII): lets satellites discover channel accounts before entering a per-organization session.
CREATE TABLE IF NOT EXISTS omni_channel_account_registry (
    channel_account_id  uuid PRIMARY KEY,
    organization_id     uuid NOT NULL REFERENCES organization(id),
    channel_kind        smallint NOT NULL,
    created_at          timestamptz NOT NULL DEFAULT now()
);

CREATE INDEX IF NOT EXISTS ix_omni_registry_kind ON omni_channel_account_registry (channel_kind);

-- channel_kind: 1 zalo_personal, 2 facebook_page
-- state: 1 connecting, 2 active, 3 degraded, 4 needs_relogin, 5 disabled
-- session_material_encrypted holds ciphertext only (encrypted by the connector, never by the store).
CREATE TABLE IF NOT EXISTS omni_channel_account (
    organization_id             uuid NOT NULL REFERENCES organization(id),
    id                          uuid NOT NULL,
    channel_kind                smallint NOT NULL,
    display_name                text NOT NULL,
    external_account_uid        text NULL,
    state                       smallint NOT NULL,
    state_reason                text NOT NULL DEFAULT '',
    session_material_encrypted  bytea NULL,
    proxy_url                   text NULL,
    created_by_member_id        uuid NOT NULL,
    created_at                  timestamptz NOT NULL DEFAULT now(),
    updated_at                  timestamptz NOT NULL DEFAULT now(),
    last_connected_at           timestamptz NULL,
    manager_member_id          uuid NULL,
    PRIMARY KEY (organization_id, id),
    -- A manager of another organization is impossible at the database level; a NULL manager is allowed (MATCH SIMPLE).
    CONSTRAINT fk_omni_channel_account_manager FOREIGN KEY (organization_id, manager_member_id) REFERENCES member (organization_id, id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_channel_account_external
    ON omni_channel_account (organization_id, channel_kind, external_account_uid)
    WHERE external_account_uid IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_omni_channel_account_manager
    ON omni_channel_account (organization_id, manager_member_id)
    WHERE manager_member_id IS NOT NULL;

CREATE TABLE IF NOT EXISTS omni_contact (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    id                  uuid NOT NULL,
    display_name        text NOT NULL,
    display_name_folded text GENERATED ALWAYS AS (nx_unaccent(lower(display_name))) STORED,
    phone               text NULL,
    avatar_object_id    uuid NULL,
    merged_into_id      uuid NULL,
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    display_name_override text NULL,
    provider_display_name text NOT NULL DEFAULT '',
    phone_source         smallint NOT NULL DEFAULT 0, -- 0 none, 1 detected in a customer message, 2 entered by an agent
    phone_digits         text GENERATED ALWAYS AS (regexp_replace(coalesce(phone, ''), '\D', '', 'g')) STORED,
    avatar_source_hash   text NULL,
    PRIMARY KEY (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_omni_contact_name_trgm
    ON omni_contact USING gin (display_name_folded gin_trgm_ops);

CREATE INDEX IF NOT EXISTS ix_omni_contact_display_name_trgm
    ON omni_contact USING gin (display_name_folded gin_trgm_ops);

CREATE INDEX IF NOT EXISTS ix_omni_contact_phone_digits
    ON omni_contact (organization_id, phone_digits);

CREATE INDEX IF NOT EXISTS ix_omni_contact_avatar_object
    ON omni_contact (organization_id, avatar_object_id)
    WHERE avatar_object_id IS NOT NULL;

CREATE TABLE IF NOT EXISTS omni_channel_identity (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    id                  uuid NOT NULL,
    contact_id          uuid NOT NULL,
    channel_account_id  uuid NOT NULL,
    provider_user_id    text NOT NULL,
    display_name        text NOT NULL,
    avatar_url          text NULL,
    created_at          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, contact_id) REFERENCES omni_contact (organization_id, id),
    FOREIGN KEY (organization_id, channel_account_id) REFERENCES omni_channel_account (organization_id, id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_channel_identity_provider
    ON omni_channel_identity (organization_id, channel_account_id, provider_user_id);

CREATE INDEX IF NOT EXISTS ix_omni_channel_identity_contact
    ON omni_channel_identity (organization_id, contact_id);

-- state: 1 open, 2 pending, 3 resolved
CREATE TABLE IF NOT EXISTS omni_conversation (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    id                  uuid NOT NULL,
    channel_account_id  uuid NOT NULL,
    contact_id          uuid NOT NULL,
    provider_thread_id  text NOT NULL,
    state               smallint NOT NULL,
    last_seq            bigint NOT NULL DEFAULT 0,
    last_message_at     timestamptz NULL,
    last_inbound_at     timestamptz NULL,
    assignee_member_ids uuid[] NOT NULL DEFAULT '{}',
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    waiting_since        timestamptz NULL,
    last_outbound_at     timestamptz NULL,
    previous_assignee_member_ids uuid[] NOT NULL DEFAULT '{}',
    escalation_count     smallint NOT NULL DEFAULT 0,
    last_escalated_at    timestamptz NULL,
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, channel_account_id) REFERENCES omni_channel_account (organization_id, id),
    FOREIGN KEY (organization_id, contact_id) REFERENCES omni_contact (organization_id, id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_conversation_thread
    ON omni_conversation (organization_id, channel_account_id, provider_thread_id);

CREATE INDEX IF NOT EXISTS ix_omni_conversation_recent
    ON omni_conversation (organization_id, last_message_at DESC);

CREATE INDEX IF NOT EXISTS ix_omni_conversation_waiting
    ON omni_conversation (organization_id, channel_account_id, waiting_since)
    WHERE waiting_since IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_omni_conversation_assignees
    ON omni_conversation USING GIN (assignee_member_ids);

CREATE INDEX IF NOT EXISTS ix_omni_conversation_keyset
    ON omni_conversation (organization_id, last_message_at DESC, id DESC);

CREATE INDEX IF NOT EXISTS ix_omni_conversation_waiting_keyset
    ON omni_conversation (organization_id, waiting_since, id)
    WHERE waiting_since IS NOT NULL;

-- direction: 1 inbound, 2 outbound, 3 internal_note
-- delivery_state: 0 none, 1 pending, 2 sent, 3 failed
CREATE TABLE IF NOT EXISTS omni_message (
    organization_id           uuid NOT NULL REFERENCES organization(id),
    conversation_id           uuid NOT NULL,
    seq                       bigint NOT NULL,
    id                        uuid NOT NULL,
    direction                 smallint NOT NULL,
    provider_message_id       text NULL,
    client_message_id         uuid NULL,
    sender_member_id          uuid NULL,
    body                      text NOT NULL DEFAULT '',
    attachment_object_id      uuid NULL,
    attachment_file_name      text NOT NULL DEFAULT '',
    attachment_content_type   text NOT NULL DEFAULT '',
    attachment_size_bytes     bigint NOT NULL DEFAULT 0,
    delivery_state            smallint NOT NULL,
    created_at                timestamptz NOT NULL DEFAULT now(),
    body_folded               text GENERATED ALWAYS AS (lower(nx_unaccent(body))) STORED,
    provider_cli_message_id   text NULL,
    quoted_message_id         uuid NULL,
    recalled_at               timestamptz NULL,
    customer_reaction         smallint NOT NULL DEFAULT 0,
    agent_reaction            smallint NOT NULL DEFAULT 0,
    PRIMARY KEY (organization_id, conversation_id, seq),
    FOREIGN KEY (organization_id, conversation_id) REFERENCES omni_conversation (organization_id, id),
    CONSTRAINT ck_omni_message_note_not_provider CHECK (direction <> 3 OR provider_message_id IS NULL),
    -- Notes never carry provider ids, recall state or reactions.
    CONSTRAINT ck_omni_message_note_no_provider_actions CHECK (
        direction <> 3
        OR (provider_cli_message_id IS NULL
            AND recalled_at IS NULL
            AND customer_reaction = 0
            AND agent_reaction = 0))
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_message_id
    ON omni_message (organization_id, id);

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_message_provider
    ON omni_message (organization_id, conversation_id, provider_message_id)
    WHERE provider_message_id IS NOT NULL;

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_message_client
    ON omni_message (organization_id, conversation_id, client_message_id)
    WHERE client_message_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_omni_message_body_trgm
    ON omni_message USING gin (body_folded gin_trgm_ops);

CREATE INDEX IF NOT EXISTS ix_omni_message_attachment_object
    ON omni_message (organization_id, attachment_object_id)
    WHERE attachment_object_id IS NOT NULL;

-- A self-referencing foreign key needs the unique index above, so it is added after it (PostgreSQL has no
-- ADD CONSTRAINT IF NOT EXISTS).
DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'fk_omni_message_quoted'
          AND conrelid = 'omni_message'::regclass)
    THEN
        ALTER TABLE omni_message
            ADD CONSTRAINT fk_omni_message_quoted
            FOREIGN KEY (organization_id, quoted_message_id) REFERENCES omni_message (organization_id, id);
    END IF;
END
$$;

CREATE TABLE IF NOT EXISTS omni_inbound_event (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    id                  uuid NOT NULL,
    channel_account_id  uuid NOT NULL,
    provider_event_key  text NOT NULL,
    payload             jsonb NOT NULL,
    received_at         timestamptz NOT NULL DEFAULT now(),
    claimed_at          timestamptz NULL,
    processed_at        timestamptz NULL,
    attempts            smallint NOT NULL DEFAULT 0,
    last_error          text NOT NULL DEFAULT '',
    next_attempt_at     timestamptz NULL,
    dead_lettered_at    timestamptz NULL,
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, channel_account_id) REFERENCES omni_channel_account (organization_id, id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_inbound_event_key
    ON omni_inbound_event (organization_id, channel_account_id, provider_event_key);

-- Claim path: unprocessed, not dead-lettered, oldest first. NULL next_attempt_at means "due now".
CREATE INDEX IF NOT EXISTS ix_omni_inbound_event_claimable
    ON omni_inbound_event (organization_id, received_at, id)
    WHERE processed_at IS NULL AND dead_lettered_at IS NULL;

-- Operator count of dead-lettered events per organization.
CREATE INDEX IF NOT EXISTS ix_omni_inbound_event_dead
    ON omni_inbound_event (organization_id)
    WHERE dead_lettered_at IS NOT NULL AND processed_at IS NULL;

-- state: 1 pending, 2 sending, 3 sent, 4 failed
CREATE TABLE IF NOT EXISTS omni_outbound_job (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    id                  uuid NOT NULL,
    channel_account_id  uuid NOT NULL,
    conversation_id     uuid NOT NULL,
    message_id          uuid NOT NULL,
    state               smallint NOT NULL,
    attempts            smallint NOT NULL DEFAULT 0,
    due_at              timestamptz NOT NULL DEFAULT now(),
    last_error          text NOT NULL DEFAULT '',
    provider_message_id text NULL,
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    kind                smallint NOT NULL DEFAULT 1, -- 1 send, 2 recall, 3 react
    reaction            smallint NOT NULL DEFAULT 0,
    requested_by_member_id uuid NULL,
    claimed_at          timestamptz NULL,
    send_started_at     timestamptz NULL,
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, message_id) REFERENCES omni_message (organization_id, id),
    FOREIGN KEY (organization_id, channel_account_id) REFERENCES omni_channel_account (organization_id, id),
    CONSTRAINT ck_omni_outbound_job_kind CHECK (kind IN (1, 2, 3))
);

CREATE INDEX IF NOT EXISTS ix_omni_outbound_job_pending
    ON omni_outbound_job (organization_id, channel_account_id, due_at)
    WHERE state = 1;

-- At most one live recall per message (pending, sending or sent): recall is idempotent.
CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_outbound_job_recall
    ON omni_outbound_job (organization_id, message_id)
    WHERE kind = 2 AND state IN (1, 2, 3);

CREATE INDEX IF NOT EXISTS ix_omni_outbound_job_claimed
    ON omni_outbound_job (organization_id, channel_account_id, claimed_at)
    WHERE state = 2;

-- kind: 1 start_qr_login, 2 cancel_qr_login, 3 disconnect_account, 4 reconnect_account
-- state: 1 pending, 2 running, 3 succeeded, 4 failed, 5 expired, 6 cancelled
CREATE TABLE IF NOT EXISTS omni_connector_command (
    organization_id         uuid NOT NULL REFERENCES organization(id),
    id                      uuid NOT NULL,
    channel_kind            smallint NOT NULL,
    channel_account_id      uuid NULL,
    kind                    smallint NOT NULL,
    state                   smallint NOT NULL,
    requested_by_member_id  uuid NOT NULL,
    result                  jsonb NOT NULL DEFAULT '{}',
    created_at              timestamptz NOT NULL DEFAULT now(),
    updated_at              timestamptz NOT NULL DEFAULT now(),
    expires_at              timestamptz NOT NULL,
    PRIMARY KEY (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_omni_connector_command_pending
    ON omni_connector_command (organization_id, channel_kind, created_at)
    WHERE state = 1;

-- Ephemeral connector commands: kind 10 typing, 11 seen (expires_at = created_at + 10 s, never retried).
COMMENT ON COLUMN omni_connector_command.kind IS
    '1 start_qr_login, 2 cancel_qr_login, 3 disconnect_account, 4 reconnect_account, 10 typing, 11 seen';

CREATE TABLE IF NOT EXISTS omni_conversation_read (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    conversation_id     uuid NOT NULL,
    member_id           uuid NOT NULL,
    last_read_seq       bigint NOT NULL DEFAULT 0,
    updated_at          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, conversation_id, member_id),
    FOREIGN KEY (organization_id, conversation_id) REFERENCES omni_conversation (organization_id, id)
);

-- Triggers: internal notes never leave Nx; NOTIFY carries ids only.

-- Recall and react jobs reference the TARGET message. Notes can never be the target of any job; recall requires an
-- outbound message (direction 2); react accepts inbound (1) or outbound (2).
CREATE OR REPLACE FUNCTION nx_omni_outbound_job_guard() RETURNS trigger
    LANGUAGE plpgsql AS $$
DECLARE
    v_direction smallint;
BEGIN
    SELECT direction INTO v_direction
    FROM omni_message
    WHERE organization_id = NEW.organization_id AND id = NEW.message_id;

    IF v_direction = 3 THEN
        RAISE EXCEPTION 'internal notes cannot be queued for outbound delivery'
            USING ERRCODE = 'check_violation';
    END IF;

    IF NEW.kind = 2 AND v_direction IS DISTINCT FROM 2 THEN
        RAISE EXCEPTION 'only outbound messages can be recalled'
            USING ERRCODE = 'check_violation';
    END IF;

    IF NEW.kind = 3 AND v_direction NOT IN (1, 2) THEN
        RAISE EXCEPTION 'only inbound or outbound messages can be reacted to'
            USING ERRCODE = 'check_violation';
    END IF;

    RETURN NEW;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_outbound_job_guard ON omni_outbound_job;
CREATE TRIGGER trg_omni_outbound_job_guard
    BEFORE INSERT ON omni_outbound_job
    FOR EACH ROW EXECUTE FUNCTION nx_omni_outbound_job_guard();

CREATE OR REPLACE FUNCTION nx_omni_notify_inbound() RETURNS trigger
    LANGUAGE plpgsql AS $$
BEGIN
    PERFORM pg_notify('nx_omni_inbound', NEW.organization_id::text || ':' || NEW.id::text);
    RETURN NULL;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_inbound_event_notify ON omni_inbound_event;
CREATE TRIGGER trg_omni_inbound_event_notify
    AFTER INSERT ON omni_inbound_event
    FOR EACH ROW EXECUTE FUNCTION nx_omni_notify_inbound();

CREATE OR REPLACE FUNCTION nx_omni_notify_outbound() RETURNS trigger
    LANGUAGE plpgsql AS $$
BEGIN
    PERFORM pg_notify(
        'nx_omni_outbound',
        NEW.organization_id::text || ':' || NEW.id::text || ':' || NEW.channel_account_id::text);
    RETURN NULL;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_outbound_job_notify ON omni_outbound_job;
CREATE TRIGGER trg_omni_outbound_job_notify
    AFTER INSERT ON omni_outbound_job
    FOR EACH ROW EXECUTE FUNCTION nx_omni_notify_outbound();

CREATE OR REPLACE FUNCTION nx_omni_notify_command() RETURNS trigger
    LANGUAGE plpgsql AS $$
BEGIN
    PERFORM pg_notify('nx_omni_command', NEW.organization_id::text || ':' || NEW.id::text);
    RETURN NULL;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_connector_command_notify ON omni_connector_command;
CREATE TRIGGER trg_omni_connector_command_notify
    AFTER INSERT ON omni_connector_command
    FOR EACH ROW EXECUTE FUNCTION nx_omni_notify_command();

CREATE OR REPLACE FUNCTION nx_omni_notify_command_result() RETURNS trigger
    LANGUAGE plpgsql AS $$
BEGIN
    PERFORM pg_notify('nx_omni_command_result', NEW.organization_id::text || ':' || NEW.id::text);
    RETURN NULL;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_connector_command_result_notify ON omni_connector_command;
CREATE TRIGGER trg_omni_connector_command_result_notify
    AFTER UPDATE OF state, result ON omni_connector_command
    FOR EACH ROW EXECUTE FUNCTION nx_omni_notify_command_result();

CREATE OR REPLACE FUNCTION nx_omni_notify_account() RETURNS trigger
    LANGUAGE plpgsql AS $$
BEGIN
    PERFORM pg_notify('nx_omni_account', NEW.organization_id::text || ':' || NEW.id::text);
    RETURN NULL;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_channel_account_notify ON omni_channel_account;
CREATE TRIGGER trg_omni_channel_account_notify
    AFTER UPDATE OF state, state_reason, display_name, manager_member_id ON omni_channel_account
    FOR EACH ROW EXECUTE FUNCTION nx_omni_notify_account();

CREATE OR REPLACE FUNCTION nx_omni_notify_delivery() RETURNS trigger
    LANGUAGE plpgsql AS $$
BEGIN
    PERFORM pg_notify(
        'nx_omni_delivery',
        NEW.organization_id::text || ':' || NEW.conversation_id::text || ':' || NEW.seq::text);
    RETURN NULL;
END
$$;

-- Recall and reaction changes fan out through the same delivery relay.
DROP TRIGGER IF EXISTS trg_omni_message_delivery_notify ON omni_message;
CREATE TRIGGER trg_omni_message_delivery_notify
    AFTER UPDATE OF delivery_state, recalled_at, customer_reaction, agent_reaction ON omni_message
    FOR EACH ROW EXECUTE FUNCTION nx_omni_notify_delivery();

-- Disabling a member clears that member's appointments in the same organization and transaction.
-- It runs with invoker rights under the caller's tenant session, so forced RLS still applies.
CREATE OR REPLACE FUNCTION nx_omni_clear_manager_on_member_disabled() RETURNS trigger
    LANGUAGE plpgsql AS $$
BEGIN
    UPDATE omni_channel_account
    SET manager_member_id = NULL,
        updated_at = now()
    WHERE organization_id = NEW.organization_id
      AND manager_member_id = NEW.id;
    RETURN NULL;
END
$$;

-- status = 3 is MemberStatus.Disabled.
DROP TRIGGER IF EXISTS trg_member_disabled_clear_account_manager ON member;
CREATE TRIGGER trg_member_disabled_clear_account_manager
    AFTER UPDATE OF status ON member
    FOR EACH ROW
    WHEN (NEW.status = 3 AND OLD.status IS DISTINCT FROM 3)
    EXECUTE FUNCTION nx_omni_clear_manager_on_member_disabled();

ALTER TABLE omni_channel_account ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_channel_account FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_channel_account_org_isolation ON omni_channel_account;
CREATE POLICY nx_omni_channel_account_org_isolation ON omni_channel_account
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_contact ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_contact FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_contact_org_isolation ON omni_contact;
CREATE POLICY nx_omni_contact_org_isolation ON omni_contact
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_channel_identity ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_channel_identity FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_channel_identity_org_isolation ON omni_channel_identity;
CREATE POLICY nx_omni_channel_identity_org_isolation ON omni_channel_identity
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_conversation ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_conversation FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_conversation_org_isolation ON omni_conversation;
CREATE POLICY nx_omni_conversation_org_isolation ON omni_conversation
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_message ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_message FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_message_org_isolation ON omni_message;
CREATE POLICY nx_omni_message_org_isolation ON omni_message
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_inbound_event ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_inbound_event FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_inbound_event_org_isolation ON omni_inbound_event;
CREATE POLICY nx_omni_inbound_event_org_isolation ON omni_inbound_event
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_outbound_job ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_outbound_job FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_outbound_job_org_isolation ON omni_outbound_job;
CREATE POLICY nx_omni_outbound_job_org_isolation ON omni_outbound_job
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_connector_command ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_connector_command FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_connector_command_org_isolation ON omni_connector_command;
CREATE POLICY nx_omni_connector_command_org_isolation ON omni_connector_command
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_conversation_read ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_conversation_read FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_conversation_read_org_isolation ON omni_conversation_read;
CREATE POLICY nx_omni_conversation_read_org_isolation ON omni_conversation_read
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

GRANT SELECT, INSERT ON omni_channel_account_registry TO nx_app;

GRANT SELECT, INSERT, UPDATE, DELETE ON
    omni_channel_account,
    omni_contact,
    omni_channel_identity,
    omni_conversation,
    omni_message,
    omni_inbound_event,
    omni_outbound_job,
    omni_connector_command,
    omni_conversation_read
TO nx_app;

-- ============================================================================
-- 7. Omnichannel routing, tags and quick replies
-- ============================================================================

-- mode: 1 manual, 2 self_claim, 3 round_robin, 4 load_balanced
-- online_policy: 1 ignore_online, 2 online_only, 3 prefer_online
-- visibility: 1 all, 2 assigned_and_unassigned, 3 assigned_only
-- off_hours_policy: 1 assign_anyway, 2 online_only, 3 queue
-- A missing row means "defaults" (the column defaults below).
CREATE TABLE IF NOT EXISTS omni_routing_settings (
    organization_id                 uuid NOT NULL REFERENCES organization(id),
    channel_account_id              uuid NOT NULL,
    mode                            smallint NOT NULL DEFAULT 1,
    online_policy                   smallint NOT NULL DEFAULT 3,
    visibility                      smallint NOT NULL DEFAULT 1,
    shuffle_each_cycle              boolean NOT NULL DEFAULT false,
    auto_assign_first_replier       boolean NOT NULL DEFAULT true,
    max_unreplied_per_agent         integer NOT NULL DEFAULT 0,
    keep_returning_customer_agent   boolean NOT NULL DEFAULT true,
    escalate_unread_after_minutes   integer NOT NULL DEFAULT 0,
    escalation_max_extra_agents     integer NOT NULL DEFAULT 1,
    use_working_hours               boolean NOT NULL DEFAULT false,
    utc_offset_minutes              smallint NOT NULL DEFAULT 420,
    working_days                    jsonb NOT NULL DEFAULT '[]',
    off_hours_policy                smallint NOT NULL DEFAULT 3,
    version                         integer NOT NULL DEFAULT 1,
    updated_at                      timestamptz NOT NULL DEFAULT now(),
    updated_by                      uuid NULL,
    PRIMARY KEY (organization_id, channel_account_id),
    FOREIGN KEY (organization_id, channel_account_id) REFERENCES omni_channel_account (organization_id, id)
);

CREATE TABLE IF NOT EXISTS omni_routing_agent (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    channel_account_id  uuid NOT NULL,
    member_id           uuid NOT NULL,
    weight              integer NOT NULL DEFAULT 1 CHECK (weight BETWEEN 1 AND 100),
    sort_order          integer NOT NULL DEFAULT 0,
    last_assigned_at    timestamptz NULL,
    PRIMARY KEY (organization_id, channel_account_id, member_id),
    FOREIGN KEY (organization_id, channel_account_id) REFERENCES omni_channel_account (organization_id, id)
);

-- Persisted weighted queue: the lowest position with remaining > 0 is served next; a refill happens when no
-- eligible member has remaining > 0. Survives restarts by design.
CREATE TABLE IF NOT EXISTS omni_routing_cycle (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    channel_account_id  uuid NOT NULL,
    member_id           uuid NOT NULL,
    position            integer NOT NULL,
    remaining           integer NOT NULL,
    PRIMARY KEY (organization_id, channel_account_id, member_id),
    FOREIGN KEY (organization_id, channel_account_id) REFERENCES omni_channel_account (organization_id, id)
);

-- availability: 1 available, 2 away, 3 locked (locked is admin-only)
CREATE TABLE IF NOT EXISTS omni_agent_status (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    member_id           uuid NOT NULL,
    availability        smallint NOT NULL DEFAULT 1,
    updated_at          timestamptz NOT NULL DEFAULT now(),
    updated_by          uuid NULL,
    PRIMARY KEY (organization_id, member_id)
);

-- A tag name is unique per organization on its folded (lower-cased, unaccented) form among non-archived tags.
CREATE TABLE IF NOT EXISTS omni_tag (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    id                  uuid NOT NULL,
    name                text NOT NULL,
    name_folded         text GENERATED ALWAYS AS (lower(nx_unaccent(name))) STORED,
    color_argb          bigint NOT NULL DEFAULT 0,
    sort_order          integer NOT NULL DEFAULT 0,
    archived            boolean NOT NULL DEFAULT false,
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    created_by          uuid NULL,
    PRIMARY KEY (organization_id, id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_tag_name_active
    ON omni_tag (organization_id, name_folded) WHERE NOT archived;

CREATE TABLE IF NOT EXISTS omni_conversation_tag (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    conversation_id     uuid NOT NULL,
    tag_id              uuid NOT NULL,
    added_by            uuid NULL,
    added_at            timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, conversation_id, tag_id),
    FOREIGN KEY (organization_id, conversation_id) REFERENCES omni_conversation (organization_id, id),
    FOREIGN KEY (organization_id, tag_id) REFERENCES omni_tag (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_omni_conversation_tag_tag
    ON omni_conversation_tag (organization_id, tag_id);

CREATE TABLE IF NOT EXISTS omni_quick_reply_topic (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    id                  uuid NOT NULL,
    name                text NOT NULL,
    color_argb          bigint NOT NULL DEFAULT 0,
    sort_order          integer NOT NULL DEFAULT 0,
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id)
);

-- scope: 1 organization, 2 personal. Deleting a topic nulls topic_id in the store (same transaction).
CREATE TABLE IF NOT EXISTS omni_quick_reply (
    organization_id         uuid NOT NULL REFERENCES organization(id),
    id                      uuid NOT NULL,
    scope                   smallint NOT NULL,
    owner_member_id         uuid NULL,
    topic_id                uuid NULL,
    shortcut                text NOT NULL,
    shortcut_folded         text GENERATED ALWAYS AS (lower(shortcut)) STORED,
    title                   text NOT NULL,
    title_folded            text GENERATED ALWAYS AS (lower(nx_unaccent(title))) STORED,
    body                    text NOT NULL,
    attachment_object_ids   uuid[] NOT NULL DEFAULT '{}',
    send_immediately        boolean NOT NULL DEFAULT false,
    sort_order              integer NOT NULL DEFAULT 0,
    created_at              timestamptz NOT NULL DEFAULT now(),
    updated_at              timestamptz NOT NULL DEFAULT now(),
    updated_by              uuid NULL,
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, topic_id) REFERENCES omni_quick_reply_topic (organization_id, id),
    CONSTRAINT ck_omni_quick_reply_scope CHECK (
        (scope = 1 AND owner_member_id IS NULL) OR (scope = 2 AND owner_member_id IS NOT NULL))
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_quick_reply_org_shortcut
    ON omni_quick_reply (organization_id, shortcut_folded) WHERE scope = 1;

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_quick_reply_personal_shortcut
    ON omni_quick_reply (organization_id, owner_member_id, shortcut_folded) WHERE scope = 2;

CREATE INDEX IF NOT EXISTS ix_omni_quick_reply_title_trgm
    ON omni_quick_reply USING GIN (title_folded gin_trgm_ops);

ALTER TABLE omni_routing_settings ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_routing_settings FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_routing_settings_org_isolation ON omni_routing_settings;
CREATE POLICY nx_omni_routing_settings_org_isolation ON omni_routing_settings
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_routing_agent ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_routing_agent FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_routing_agent_org_isolation ON omni_routing_agent;
CREATE POLICY nx_omni_routing_agent_org_isolation ON omni_routing_agent
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_routing_cycle ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_routing_cycle FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_routing_cycle_org_isolation ON omni_routing_cycle;
CREATE POLICY nx_omni_routing_cycle_org_isolation ON omni_routing_cycle
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_agent_status ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_agent_status FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_agent_status_org_isolation ON omni_agent_status;
CREATE POLICY nx_omni_agent_status_org_isolation ON omni_agent_status
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_tag ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_tag FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_tag_org_isolation ON omni_tag;
CREATE POLICY nx_omni_tag_org_isolation ON omni_tag
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_conversation_tag ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_conversation_tag FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_conversation_tag_org_isolation ON omni_conversation_tag;
CREATE POLICY nx_omni_conversation_tag_org_isolation ON omni_conversation_tag
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_quick_reply_topic ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_quick_reply_topic FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_quick_reply_topic_org_isolation ON omni_quick_reply_topic;
CREATE POLICY nx_omni_quick_reply_topic_org_isolation ON omni_quick_reply_topic
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_quick_reply ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_quick_reply FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_quick_reply_org_isolation ON omni_quick_reply;
CREATE POLICY nx_omni_quick_reply_org_isolation ON omni_quick_reply
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

GRANT SELECT, INSERT, UPDATE, DELETE ON
    omni_routing_settings,
    omni_routing_agent,
    omni_routing_cycle,
    omni_agent_status,
    omni_tag,
    omni_conversation_tag,
    omni_quick_reply_topic,
    omni_quick_reply
TO nx_app;
