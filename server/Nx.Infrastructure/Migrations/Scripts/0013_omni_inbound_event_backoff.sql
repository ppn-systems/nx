-- Migration 0013: backoff and dead-letter markers for inbound provider events.
-- Idempotent; DDL only, no DML (forced RLS from 0002 would fail closed without nx.organization_id).
-- The forced RLS policy nx_omni_inbound_event_org_isolation and the nx_app table grant from 0002 already cover
-- the new columns; neither is touched here. NULL next_attempt_at means "due now", so existing rows and the
-- connector insert keep working.
-- Operator re-queue (documentation only): inside that organization's session, clear dead_lettered_at and
-- next_attempt_at and reset attempts to 0 on the row identified by (organization_id, id).

ALTER TABLE omni_inbound_event
    ADD COLUMN IF NOT EXISTS next_attempt_at   timestamptz NULL,
    ADD COLUMN IF NOT EXISTS dead_lettered_at timestamptz NULL;

-- Claim path: unprocessed, not dead-lettered, oldest first. Replaces the 0002 partial index.
CREATE INDEX IF NOT EXISTS ix_omni_inbound_event_claimable
    ON omni_inbound_event (organization_id, received_at, id)
    WHERE processed_at IS NULL AND dead_lettered_at IS NULL;
DROP INDEX IF EXISTS ix_omni_inbound_event_pending;

-- Operator count of dead-lettered events per organization.
CREATE INDEX IF NOT EXISTS ix_omni_inbound_event_dead
    ON omni_inbound_event (organization_id)
    WHERE dead_lettered_at IS NOT NULL AND processed_at IS NULL;
