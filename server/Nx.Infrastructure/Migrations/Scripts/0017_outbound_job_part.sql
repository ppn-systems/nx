-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Outbound job part (prompt 183): 0 whole message, 1 attachment only, 2 text only. A caption that a channel cannot carry with its file is delivered as two ordered jobs of one message. Idempotent; existing rows keep part 0.
ALTER TABLE omni_outbound_job ADD COLUMN IF NOT EXISTS part smallint NOT NULL DEFAULT 0;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'ck_omni_outbound_job_part' AND conrelid = 'omni_outbound_job'::regclass) THEN
        ALTER TABLE omni_outbound_job ADD CONSTRAINT ck_omni_outbound_job_part CHECK (part IN (0, 1, 2));
    END IF;
END
$$;

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_outbound_job_send_part
    ON omni_outbound_job (organization_id, message_id, part)
    WHERE kind = 1;
