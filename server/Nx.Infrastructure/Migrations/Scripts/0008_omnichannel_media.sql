-- Migration 0008: omnichannel media re-hosting (Zalo attachments and contact avatars in private S3).
-- Idempotent; no table is created, so forced RLS from 0002 is unchanged.
-- File names, URLs and message text are personal data: they are never placed in NOTIFY payloads or logs.

-- ============================================================================
-- 1. storage_object: satellite-created OmniMedia objects (purpose 5) have no human uploader
-- ============================================================================

ALTER TABLE storage_object
    ALTER COLUMN uploader_id DROP NOT NULL;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'ck_storage_object_uploader_required'
          AND conrelid = 'storage_object'::regclass)
    THEN
        ALTER TABLE storage_object
            ADD CONSTRAINT ck_storage_object_uploader_required
            CHECK (uploader_id IS NOT NULL OR purpose = 5);
    END IF;
END
$$;

-- ============================================================================
-- 2. omni_contact: hash of the provider avatar URL path, to avoid re-uploading an unchanged avatar
-- ============================================================================

ALTER TABLE omni_contact
    ADD COLUMN IF NOT EXISTS avatar_source_hash text NULL;

-- Index used to answer "is this object the avatar of a contact the caller can see" and
-- "which messages reference this object" without scanning the tenant.
CREATE INDEX IF NOT EXISTS ix_omni_message_attachment_object
    ON omni_message (organization_id, attachment_object_id)
    WHERE attachment_object_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_omni_contact_avatar_object
    ON omni_contact (organization_id, avatar_object_id)
    WHERE avatar_object_id IS NOT NULL;
