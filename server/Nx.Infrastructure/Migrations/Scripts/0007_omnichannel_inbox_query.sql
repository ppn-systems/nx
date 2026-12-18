-- Migration 0007: omnichannel inbox query (filters, unaccented search, phone detection, contact profile).
-- Idempotent (IF NOT EXISTS); no table is created, so forced RLS from 0002 is unchanged.
-- Phone numbers and search text are personal data: they are never placed in NOTIFY payloads or logs.

-- ============================================================================
-- 1. Contact profile: agent-edited name override, provider name, phone source
-- ============================================================================

-- display_name stays the effective name, maintained by the store as COALESCE(display_name_override, provider_display_name).
ALTER TABLE omni_contact
    ADD COLUMN IF NOT EXISTS display_name_override text NULL,
    ADD COLUMN IF NOT EXISTS provider_display_name text NOT NULL DEFAULT '';

-- phone_source: 0 none, 1 detected in a customer message, 2 entered by an agent (never overwritten by detection).
ALTER TABLE omni_contact
    ADD COLUMN IF NOT EXISTS phone_source smallint NOT NULL DEFAULT 0;

-- Existing rows only ever carried the provider name; backfill it once (a no-op on re-run: the override is still NULL).
UPDATE omni_contact
SET provider_display_name = display_name
WHERE provider_display_name = '' AND display_name_override IS NULL;

-- Existing phones, if any, were entered by agents.
UPDATE omni_contact
SET phone_source = 2
WHERE phone IS NOT NULL AND phone <> '' AND phone_source = 0;

ALTER TABLE omni_contact
    ADD COLUMN IF NOT EXISTS phone_digits text
    GENERATED ALWAYS AS (regexp_replace(coalesce(phone, ''), '\D', '', 'g')) STORED;

-- ============================================================================
-- 2. Search: folded message body (all directions, notes included: notes are agent-only) and contact lookups
-- ============================================================================

ALTER TABLE omni_message
    ADD COLUMN IF NOT EXISTS body_folded text
    GENERATED ALWAYS AS (lower(nx_unaccent(body))) STORED;

CREATE INDEX IF NOT EXISTS ix_omni_message_body_trgm
    ON omni_message USING gin (body_folded gin_trgm_ops);

CREATE INDEX IF NOT EXISTS ix_omni_contact_display_name_trgm
    ON omni_contact USING gin (display_name_folded gin_trgm_ops);

CREATE INDEX IF NOT EXISTS ix_omni_contact_phone_digits
    ON omni_contact (organization_id, phone_digits);

-- ============================================================================
-- 3. Keyset paging
-- ============================================================================

CREATE INDEX IF NOT EXISTS ix_omni_conversation_keyset
    ON omni_conversation (organization_id, last_message_at DESC, id DESC);

CREATE INDEX IF NOT EXISTS ix_omni_conversation_waiting_keyset
    ON omni_conversation (organization_id, waiting_since, id)
    WHERE waiting_since IS NOT NULL;
