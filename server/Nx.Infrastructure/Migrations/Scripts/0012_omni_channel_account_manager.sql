-- Migration 0012: optional appointed manager per channel account (re-assigns that account's conversations).
-- Idempotent; no DML (forced RLS from 0002 would fail closed without nx.organization_id).
-- The appointment grants no permission node; it is a per-account exception checked in the application service.

ALTER TABLE omni_channel_account
    ADD COLUMN IF NOT EXISTS manager_member_id uuid NULL;

-- Composite foreign key: a manager of another organization is impossible at the database level.
-- A NULL manager is allowed (default MATCH SIMPLE). PostgreSQL has no ADD CONSTRAINT IF NOT EXISTS.
DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'fk_omni_channel_account_manager') THEN
        ALTER TABLE omni_channel_account
            ADD CONSTRAINT fk_omni_channel_account_manager
            FOREIGN KEY (organization_id, manager_member_id) REFERENCES member (organization_id, id);
    END IF;
END
$$;

CREATE INDEX IF NOT EXISTS ix_omni_channel_account_manager
    ON omni_channel_account (organization_id, manager_member_id)
    WHERE manager_member_id IS NOT NULL;

-- Live refresh: also notify (ids only) when the manager changes. The function is unchanged (0004).
DROP TRIGGER IF EXISTS trg_omni_channel_account_notify ON omni_channel_account;
CREATE TRIGGER trg_omni_channel_account_notify
    AFTER UPDATE OF state, state_reason, display_name, manager_member_id ON omni_channel_account
    FOR EACH ROW EXECUTE FUNCTION nx_omni_notify_account();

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
