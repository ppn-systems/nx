-- Migration 0009: omnichannel message actions (quote reply, recall, reactions) plus ephemeral typing/seen commands.
-- Idempotent; no table is created, so forced RLS from 0002 is unchanged.
-- Message text and quote content are personal data: they are never placed in NOTIFY payloads or logs.

-- ============================================================================
-- 1. omni_message: provider cli id, quote, recall and reaction state
-- ============================================================================

ALTER TABLE omni_message
    ADD COLUMN IF NOT EXISTS provider_cli_message_id text NULL,
    ADD COLUMN IF NOT EXISTS quoted_message_id       uuid NULL,
    ADD COLUMN IF NOT EXISTS recalled_at             timestamptz NULL,
    ADD COLUMN IF NOT EXISTS customer_reaction       smallint NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS agent_reaction          smallint NOT NULL DEFAULT 0;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'fk_omni_message_quoted'
          AND conrelid = 'omni_message'::regclass)
    THEN
        ALTER TABLE omni_message
            ADD CONSTRAINT fk_omni_message_quoted
            FOREIGN KEY (organization_id, quoted_message_id) REFERENCES omni_message (organization_id, id);
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'ck_omni_message_note_no_provider_actions'
          AND conrelid = 'omni_message'::regclass)
    THEN
        -- Notes never carry provider ids, recall state or reactions.
        ALTER TABLE omni_message
            ADD CONSTRAINT ck_omni_message_note_no_provider_actions
            CHECK (direction <> 3
                   OR (provider_cli_message_id IS NULL
                       AND recalled_at IS NULL
                       AND customer_reaction = 0
                       AND agent_reaction = 0));
    END IF;
END
$$;

-- ============================================================================
-- 2. omni_outbound_job: kind (1 send, 2 recall, 3 react) and reaction
-- ============================================================================

ALTER TABLE omni_outbound_job
    ADD COLUMN IF NOT EXISTS kind     smallint NOT NULL DEFAULT 1,
    ADD COLUMN IF NOT EXISTS reaction smallint NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS requested_by_member_id uuid NULL;

-- At most one live recall per message (pending, sending or sent): recall is idempotent.
CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_outbound_job_recall
    ON omni_outbound_job (organization_id, message_id)
    WHERE kind = 2 AND state IN (1, 2, 3);

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'ck_omni_outbound_job_kind'
          AND conrelid = 'omni_outbound_job'::regclass)
    THEN
        ALTER TABLE omni_outbound_job
            ADD CONSTRAINT ck_omni_outbound_job_kind CHECK (kind IN (1, 2, 3));
    END IF;
END
$$;

-- Recall and react jobs reference the TARGET message. Notes can never be the target of any job; recall requires an
-- outbound message (direction 2); react accepts inbound (1) or outbound (2).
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

    IF NEW.kind = 2 AND v_direction IS DISTINCT FROM 2 THEN
        RAISE EXCEPTION 'only outbound messages can be recalled'
            USING ERRCODE = 'check_violation';
    END IF;

    IF NEW.kind = 3 AND v_direction NOT IN (1, 2) THEN
        RAISE EXCEPTION 'only inbound or outbound messages can be reacted to'
            USING ERRCODE = 'check_violation';
    END IF;

    RETURN NEW;
END
$$;

-- ============================================================================
-- 3. Realtime: recall and reaction changes fan out through the existing delivery relay
-- ============================================================================

DROP TRIGGER IF EXISTS trg_omni_message_delivery_notify ON omni_message;
CREATE TRIGGER trg_omni_message_delivery_notify
    AFTER UPDATE OF delivery_state, recalled_at, customer_reaction, agent_reaction ON omni_message
    FOR EACH ROW EXECUTE FUNCTION nx_omni_notify_delivery();

-- ============================================================================
-- 4. Ephemeral connector commands: kind 10 typing, 11 seen (expires_at = created_at + 10 s, never retried)
-- ============================================================================

COMMENT ON COLUMN omni_connector_command.kind IS
    '1 start_qr_login, 2 cancel_qr_login, 3 disconnect_account, 4 reconnect_account, 10 typing, 11 seen';
