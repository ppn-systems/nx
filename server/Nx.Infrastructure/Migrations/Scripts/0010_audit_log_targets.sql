-- Audit log: generic target (kind + id) and keyset/filter indexes.
-- Idempotent. Grants and RLS are unchanged: nx_app keeps SELECT, INSERT only.

ALTER TABLE audit_log
    ADD COLUMN IF NOT EXISTS target_kind smallint NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS target_id uuid;

UPDATE audit_log
SET target_kind = 2, target_id = target_session_id
WHERE target_kind = 0 AND target_id IS NULL AND target_session_id IS NOT NULL;

UPDATE audit_log
SET target_kind = 1, target_id = target_member_id
WHERE target_kind = 0 AND target_id IS NULL AND target_member_id IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_audit_log_actor
    ON audit_log (organization_id, actor_member_id, id DESC);

CREATE INDEX IF NOT EXISTS ix_audit_log_action
    ON audit_log (organization_id, action, id DESC);

CREATE INDEX IF NOT EXISTS ix_audit_log_target_member
    ON audit_log (organization_id, target_member_id, id DESC);
