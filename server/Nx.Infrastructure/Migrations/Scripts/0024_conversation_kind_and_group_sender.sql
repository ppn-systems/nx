-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Omnichannel group conversations (prompt 313): conversation kind, group member count and the per-message group sender. Idempotent, additive; existing rows stay direct.
ALTER TABLE omni_conversation ADD COLUMN IF NOT EXISTS kind smallint NOT NULL DEFAULT 0;
ALTER TABLE omni_conversation ADD COLUMN IF NOT EXISTS group_member_count integer NOT NULL DEFAULT 0;
ALTER TABLE omni_message ADD COLUMN IF NOT EXISTS sender_provider_user_id text NULL;
ALTER TABLE omni_message ADD COLUMN IF NOT EXISTS sender_display_name text NULL;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'ck_omni_conversation_kind'
          AND conrelid = 'omni_conversation'::regclass)
    THEN
        ALTER TABLE omni_conversation
            ADD CONSTRAINT ck_omni_conversation_kind CHECK (kind IN (0, 1));
    END IF;
END
$$;
