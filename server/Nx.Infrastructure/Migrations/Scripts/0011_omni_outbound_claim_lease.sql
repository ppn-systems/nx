-- Migration 0011: claim lease for omni_outbound_job so a stranded 'sending' row can be recovered.
-- Idempotent; no DML (forced RLS from 0002 would fail closed without nx.organization_id).
-- Rows already in state = 2 have claimed_at IS NULL; sweeps use COALESCE(claimed_at, updated_at).

ALTER TABLE omni_outbound_job
    ADD COLUMN IF NOT EXISTS claimed_at       timestamptz NULL,
    ADD COLUMN IF NOT EXISTS send_started_at timestamptz NULL;

CREATE INDEX IF NOT EXISTS ix_omni_outbound_job_claimed
    ON omni_outbound_job (organization_id, channel_account_id, claimed_at)
    WHERE state = 2;
