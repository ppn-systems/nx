-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Retention and purge (prompt 158): organization legal hold, per-room purge watermark, durable object-delete queue columns,
-- supporting indexes, and a SECURITY DEFINER audit purge so audit_log stays append-only (SELECT, INSERT) for nx_app.
-- Every statement is idempotent; no data is rewritten (all defaults are constants).
ALTER TABLE organization ADD COLUMN IF NOT EXISTS legal_hold boolean NOT NULL DEFAULT false;

ALTER TABLE room ADD COLUMN IF NOT EXISTS purged_below_seq bigint NOT NULL DEFAULT 0;

-- storage_object.status: 1 pending, 2 committed, 3 pending_delete (queued for physical deletion, never downloadable).
ALTER TABLE storage_object
    ADD COLUMN IF NOT EXISTS purge_requested_at timestamptz NULL,
    ADD COLUMN IF NOT EXISTS purge_attempts integer NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS purge_next_attempt_at timestamptz NULL;

CREATE INDEX IF NOT EXISTS ix_message_unpurged_expired
    ON message (organization_id, expires_at)
    WHERE expires_at IS NOT NULL AND (body IS NOT NULL OR attachment_object_id IS NOT NULL);

CREATE INDEX IF NOT EXISTS ix_storage_object_pending_delete
    ON storage_object (organization_id, purge_next_attempt_at)
    WHERE status = 3;

CREATE INDEX IF NOT EXISTS ix_device_session_retention
    ON device_session (organization_id, absolute_expires_at);

-- Deletes at most p_limit audit rows of p_organization_id: sign-in rows (action 6) older than p_sign_in_cutoff, or any row older
-- than p_audit_cutoff. Refuses any organization other than the transaction's nx.organization_id.
CREATE OR REPLACE FUNCTION nx_purge_audit_log(
    p_organization_id uuid,
    p_sign_in_cutoff timestamptz,
    p_audit_cutoff timestamptz,
    p_limit integer)
RETURNS integer
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
DECLARE
    v_current uuid := NULLIF(current_setting('nx.organization_id', true), '')::uuid;
    v_deleted integer;
BEGIN
    IF v_current IS NULL OR p_organization_id IS DISTINCT FROM v_current THEN
        RAISE EXCEPTION 'nx_purge_audit_log: organization mismatch' USING ERRCODE = '42501';
    END IF;

    -- Legal hold wins over every purge.
    IF EXISTS (SELECT 1 FROM organization o WHERE o.id = p_organization_id AND o.legal_hold) THEN
        RETURN 0;
    END IF;

    WITH victims AS (
        SELECT a.id
        FROM audit_log a
        WHERE a.organization_id = p_organization_id
          AND ((a.action = 6 AND a.created_at < p_sign_in_cutoff) OR a.created_at < p_audit_cutoff)
        ORDER BY a.created_at
        LIMIT GREATEST(p_limit, 0)
    ), removed AS (
        DELETE FROM audit_log d
        USING victims v
        WHERE d.organization_id = p_organization_id AND d.id = v.id
        RETURNING 1
    )
    SELECT count(*)::integer INTO v_deleted FROM removed;

    RETURN v_deleted;
END;
$$;

REVOKE ALL ON FUNCTION nx_purge_audit_log(uuid, timestamptz, timestamptz, integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION nx_purge_audit_log(uuid, timestamptz, timestamptz, integer) TO nx_app;
