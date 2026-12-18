-- Migration 0003: Push delivery (Nx.FCM satellite).
-- push_device holds per-device push tokens (FCM / APNs / WNS); notification_outbox gains delivery state.
-- Forced RLS keyed on nx.organization_id (same pattern as 0001). NOTIFY payloads carry ids only.

-- ============================================================================
-- 1. Device registry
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

-- ============================================================================
-- 2. Outbox delivery bookkeeping
-- ============================================================================

-- state: 1 pending, 2 sending, 3 sent, 4 failed, 5 no_device
ALTER TABLE notification_outbox ADD COLUMN IF NOT EXISTS state smallint NOT NULL DEFAULT 1;
ALTER TABLE notification_outbox ADD COLUMN IF NOT EXISTS claimed_at timestamptz NULL;
ALTER TABLE notification_outbox ADD COLUMN IF NOT EXISTS sent_at timestamptz NULL;
ALTER TABLE notification_outbox ADD COLUMN IF NOT EXISTS last_error text NOT NULL DEFAULT '';

CREATE INDEX IF NOT EXISTS ix_notification_outbox_pending
    ON notification_outbox (organization_id, due_at)
    WHERE state = 1;

CREATE INDEX IF NOT EXISTS ix_notification_outbox_sending
    ON notification_outbox (organization_id, claimed_at)
    WHERE state = 2;

-- ============================================================================
-- 3. NOTIFY (ids only, never content)
-- ============================================================================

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

-- ============================================================================
-- 4. Row-level security
-- ============================================================================

ALTER TABLE push_device ENABLE ROW LEVEL SECURITY;
ALTER TABLE push_device FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_push_device_org_isolation ON push_device;
CREATE POLICY nx_push_device_org_isolation ON push_device
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

-- ============================================================================
-- 5. Runtime Application Role Grants
-- ============================================================================

GRANT SELECT, INSERT, UPDATE, DELETE ON push_device TO nx_app;
