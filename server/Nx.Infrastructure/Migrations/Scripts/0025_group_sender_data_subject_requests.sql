-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Data-subject requests for Zalo group senders (prompt 317): kinds 4 (export) and 5 (anonymise). Idempotent, forward-only.
-- subject_provider_user_id is nullable on purpose: the store nulls it when the request reaches a terminal status.
ALTER TABLE data_subject_request ADD COLUMN IF NOT EXISTS subject_channel_account_id uuid NULL;
ALTER TABLE data_subject_request ADD COLUMN IF NOT EXISTS subject_provider_user_id text NULL;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'fk_dsr_channel_account'
          AND conrelid = 'data_subject_request'::regclass)
    THEN
        ALTER TABLE data_subject_request
            ADD CONSTRAINT fk_dsr_channel_account FOREIGN KEY (organization_id, subject_channel_account_id)
            REFERENCES omni_channel_account (organization_id, id);
    END IF;
END
$$;

ALTER TABLE data_subject_request DROP CONSTRAINT IF EXISTS ck_dsr_subject;
ALTER TABLE data_subject_request ADD CONSTRAINT ck_dsr_subject CHECK (
    (kind IN (1, 2) AND subject_member_id IS NOT NULL AND subject_contact_id IS NULL AND subject_channel_account_id IS NULL)
    OR (kind = 3 AND subject_contact_id IS NOT NULL AND subject_member_id IS NULL AND subject_channel_account_id IS NULL)
    OR (kind IN (4, 5) AND subject_channel_account_id IS NOT NULL AND subject_member_id IS NULL AND subject_contact_id IS NULL));

DROP INDEX IF EXISTS ux_dsr_active;
CREATE UNIQUE INDEX ux_dsr_active
    ON data_subject_request (organization_id, kind, COALESCE(subject_member_id, subject_contact_id, subject_channel_account_id), COALESCE(subject_provider_user_id, ''))
    WHERE status IN (1, 2);
