-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Outbound recall retired (prompts 186, 199, 202): no code creates a kind 2 job. Removes leftover rows, the recall index, kind 2 from the kind check and the recall branch of the guard. Idempotent.

-- omni_outbound_job is FORCE ROW LEVEL SECURITY and its policy needs the nx.organization_id GUC, which a migration does not set:
-- lift FORCE for this single cross-organization data fix and restore it immediately (same transaction, as 0016 does for room).
ALTER TABLE omni_outbound_job NO FORCE ROW LEVEL SECURITY;
DELETE FROM omni_outbound_job WHERE kind = 2;
ALTER TABLE omni_outbound_job FORCE ROW LEVEL SECURITY;

DROP INDEX IF EXISTS ux_omni_outbound_job_recall;

ALTER TABLE omni_outbound_job DROP CONSTRAINT IF EXISTS ck_omni_outbound_job_kind;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'ck_omni_outbound_job_kind' AND conrelid = 'omni_outbound_job'::regclass) THEN
        ALTER TABLE omni_outbound_job ADD CONSTRAINT ck_omni_outbound_job_kind CHECK (kind IN (1, 3));
    END IF;
END
$$;

-- React jobs reference the TARGET message. Notes can never be the target of any job; react accepts inbound (1) or outbound (2).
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

    IF NEW.kind = 3 AND v_direction NOT IN (1, 2) THEN
        RAISE EXCEPTION 'only inbound or outbound messages can be reacted to'
            USING ERRCODE = 'check_violation';
    END IF;

    RETURN NEW;
END
$$;
