-- Migration 0005: Member Profiles, S3 Storage Objects, Group Management, Preferences, Disappearing Messages, and Room Board

-- 1. Member profile columns
ALTER TABLE member ADD COLUMN IF NOT EXISTS avatar_object_id uuid NULL;
ALTER TABLE member ADD COLUMN IF NOT EXISTS cover_object_id uuid NULL;
ALTER TABLE member ADD COLUMN IF NOT EXISTS bio_description text NOT NULL DEFAULT '';
ALTER TABLE member ADD COLUMN IF NOT EXISTS gender smallint NOT NULL DEFAULT 0;
ALTER TABLE member ADD COLUMN IF NOT EXISTS birth_day smallint NOT NULL DEFAULT 0;
ALTER TABLE member ADD COLUMN IF NOT EXISTS birth_month smallint NOT NULL DEFAULT 0;
ALTER TABLE member ADD COLUMN IF NOT EXISTS birth_year smallint NOT NULL DEFAULT 0;
ALTER TABLE member ADD COLUMN IF NOT EXISTS phone_number text NOT NULL DEFAULT '';

-- 2. Room avatar, group management policy, and disappearing messages
ALTER TABLE room ADD COLUMN IF NOT EXISTS avatar_object_id uuid NULL;
ALTER TABLE room ADD COLUMN IF NOT EXISTS member_permissions integer NOT NULL DEFAULT 15;
ALTER TABLE room ADD COLUMN IF NOT EXISTS highlight_admin_messages boolean NOT NULL DEFAULT true;
ALTER TABLE room ADD COLUMN IF NOT EXISTS allow_new_member_history boolean NOT NULL DEFAULT true;
ALTER TABLE room ADD COLUMN IF NOT EXISTS disappearing_seconds integer NOT NULL DEFAULT 0;

-- 3. Per-member conversation pin, hide, and clear-history cursor
ALTER TABLE room_member ADD COLUMN IF NOT EXISTS is_pinned boolean NOT NULL DEFAULT false;
ALTER TABLE room_member ADD COLUMN IF NOT EXISTS pinned_at timestamptz NULL;
ALTER TABLE room_member ADD COLUMN IF NOT EXISTS is_hidden boolean NOT NULL DEFAULT false;
ALTER TABLE room_member ADD COLUMN IF NOT EXISTS cleared_before_seq bigint NOT NULL DEFAULT 0;

-- 4. Message attachment metadata and disappearing expiry
ALTER TABLE message ADD COLUMN IF NOT EXISTS expires_at timestamptz NULL;
ALTER TABLE message ADD COLUMN IF NOT EXISTS attachment_object_id uuid NULL;
ALTER TABLE message ADD COLUMN IF NOT EXISTS attachment_file_name text NOT NULL DEFAULT '';
ALTER TABLE message ADD COLUMN IF NOT EXISTS attachment_content_type text NOT NULL DEFAULT '';
ALTER TABLE message ADD COLUMN IF NOT EXISTS attachment_size_bytes bigint NOT NULL DEFAULT 0;
ALTER TABLE message ADD COLUMN IF NOT EXISTS attachment_width integer NOT NULL DEFAULT 0;
ALTER TABLE message ADD COLUMN IF NOT EXISTS attachment_height integer NOT NULL DEFAULT 0;

CREATE INDEX IF NOT EXISTS ix_message_expires
    ON message (organization_id, room_id, expires_at)
    WHERE expires_at IS NOT NULL;

-- 5. S3 object metadata registry (binary bytes live in S3-compatible private buckets, never in PostgreSQL)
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

ALTER TABLE storage_object ENABLE ROW LEVEL SECURITY;
ALTER TABLE storage_object FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_storage_object_org_isolation ON storage_object;
CREATE POLICY nx_storage_object_org_isolation ON storage_object
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

GRANT SELECT, INSERT, UPDATE, DELETE ON storage_object TO nx_app;

-- 6. Room shared board (notes and reminders)
CREATE TABLE IF NOT EXISTS room_board_item (
    organization_id     uuid NOT NULL,
    id                  uuid NOT NULL,
    room_id             uuid NOT NULL,
    author_id           uuid NOT NULL,
    kind                smallint NOT NULL, -- 1 note, 2 reminder
    title               text NOT NULL,
    content             text NOT NULL DEFAULT '',
    due_at              timestamptz NULL,
    is_pinned           boolean NOT NULL DEFAULT false,
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, room_id) REFERENCES room (organization_id, id) ON DELETE CASCADE,
    FOREIGN KEY (organization_id, author_id) REFERENCES member (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_room_board_item_room
    ON room_board_item (organization_id, room_id, is_pinned DESC, updated_at DESC);

ALTER TABLE room_board_item ENABLE ROW LEVEL SECURITY;
ALTER TABLE room_board_item FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_room_board_item_org_isolation ON room_board_item;
CREATE POLICY nx_room_board_item_org_isolation ON room_board_item
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

GRANT SELECT, INSERT, UPDATE, DELETE ON room_board_item TO nx_app;
