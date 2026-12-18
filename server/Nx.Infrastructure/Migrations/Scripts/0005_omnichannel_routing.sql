-- Migration 0005: Omnichannel auto-distribution (routing settings, agent pool, weighted cycle, availability).
-- Every table carries organization_id first in its primary key and is protected by forced RLS.
-- Idempotent: safe to apply more than once.

-- ============================================================================
-- 1. Routing tables
-- ============================================================================

-- mode: 1 manual, 2 self_claim, 3 round_robin, 4 load_balanced
-- online_policy: 1 ignore_online, 2 online_only, 3 prefer_online
-- visibility: 1 all, 2 assigned_and_unassigned, 3 assigned_only
-- off_hours_policy: 1 assign_anyway, 2 online_only, 3 queue
-- A missing row means "defaults" (the column defaults below).
CREATE TABLE IF NOT EXISTS omni_routing_settings (
    organization_id                 uuid NOT NULL REFERENCES organization(id),
    channel_account_id              uuid NOT NULL,
    mode                            smallint NOT NULL DEFAULT 1,
    online_policy                   smallint NOT NULL DEFAULT 3,
    visibility                      smallint NOT NULL DEFAULT 1,
    shuffle_each_cycle              boolean NOT NULL DEFAULT false,
    auto_assign_first_replier       boolean NOT NULL DEFAULT true,
    max_unreplied_per_agent         integer NOT NULL DEFAULT 0,
    keep_returning_customer_agent   boolean NOT NULL DEFAULT true,
    escalate_unread_after_minutes   integer NOT NULL DEFAULT 0,
    escalation_max_extra_agents     integer NOT NULL DEFAULT 1,
    use_working_hours               boolean NOT NULL DEFAULT false,
    utc_offset_minutes              smallint NOT NULL DEFAULT 420,
    working_days                    jsonb NOT NULL DEFAULT '[]',
    off_hours_policy                smallint NOT NULL DEFAULT 3,
    version                         integer NOT NULL DEFAULT 1,
    updated_at                      timestamptz NOT NULL DEFAULT now(),
    updated_by                      uuid NULL,
    PRIMARY KEY (organization_id, channel_account_id),
    FOREIGN KEY (organization_id, channel_account_id) REFERENCES omni_channel_account (organization_id, id)
);

CREATE TABLE IF NOT EXISTS omni_routing_agent (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    channel_account_id  uuid NOT NULL,
    member_id           uuid NOT NULL,
    weight              integer NOT NULL DEFAULT 1 CHECK (weight BETWEEN 1 AND 100),
    sort_order          integer NOT NULL DEFAULT 0,
    last_assigned_at    timestamptz NULL,
    PRIMARY KEY (organization_id, channel_account_id, member_id),
    FOREIGN KEY (organization_id, channel_account_id) REFERENCES omni_channel_account (organization_id, id)
);

-- Persisted weighted queue: the lowest position with remaining > 0 is served next; a refill happens when no
-- eligible member has remaining > 0. Survives restarts by design.
CREATE TABLE IF NOT EXISTS omni_routing_cycle (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    channel_account_id  uuid NOT NULL,
    member_id           uuid NOT NULL,
    position            integer NOT NULL,
    remaining           integer NOT NULL,
    PRIMARY KEY (organization_id, channel_account_id, member_id),
    FOREIGN KEY (organization_id, channel_account_id) REFERENCES omni_channel_account (organization_id, id)
);

-- availability: 1 available, 2 away, 3 locked (locked is admin-only)
CREATE TABLE IF NOT EXISTS omni_agent_status (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    member_id           uuid NOT NULL,
    availability        smallint NOT NULL DEFAULT 1,
    updated_at          timestamptz NOT NULL DEFAULT now(),
    updated_by          uuid NULL,
    PRIMARY KEY (organization_id, member_id)
);

-- ============================================================================
-- 2. Conversation columns
-- ============================================================================

ALTER TABLE omni_conversation
    ADD COLUMN IF NOT EXISTS waiting_since timestamptz NULL,
    ADD COLUMN IF NOT EXISTS last_outbound_at timestamptz NULL,
    ADD COLUMN IF NOT EXISTS previous_assignee_member_ids uuid[] NOT NULL DEFAULT '{}',
    ADD COLUMN IF NOT EXISTS escalation_count smallint NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS last_escalated_at timestamptz NULL;

-- Backfill: a conversation is waiting when its latest customer-visible message is inbound.
UPDATE omni_conversation AS c
SET waiting_since = c.last_inbound_at
WHERE c.waiting_since IS NULL
  AND c.last_inbound_at IS NOT NULL
  AND NOT EXISTS (
      SELECT 1
      FROM omni_message AS m
      WHERE m.organization_id = c.organization_id
        AND m.conversation_id = c.id
        AND m.direction = 2
        AND m.created_at >= c.last_inbound_at);

CREATE INDEX IF NOT EXISTS ix_omni_conversation_waiting
    ON omni_conversation (organization_id, channel_account_id, waiting_since)
    WHERE waiting_since IS NOT NULL;

CREATE INDEX IF NOT EXISTS ix_omni_conversation_assignees
    ON omni_conversation USING GIN (assignee_member_ids);

-- ============================================================================
-- 3. Forced row-level security
-- ============================================================================

ALTER TABLE omni_routing_settings ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_routing_settings FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_routing_settings_org_isolation ON omni_routing_settings;
CREATE POLICY nx_omni_routing_settings_org_isolation ON omni_routing_settings
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_routing_agent ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_routing_agent FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_routing_agent_org_isolation ON omni_routing_agent;
CREATE POLICY nx_omni_routing_agent_org_isolation ON omni_routing_agent
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_routing_cycle ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_routing_cycle FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_routing_cycle_org_isolation ON omni_routing_cycle;
CREATE POLICY nx_omni_routing_cycle_org_isolation ON omni_routing_cycle
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_agent_status ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_agent_status FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_agent_status_org_isolation ON omni_agent_status;
CREATE POLICY nx_omni_agent_status_org_isolation ON omni_agent_status
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

GRANT SELECT, INSERT, UPDATE, DELETE ON omni_routing_settings TO nx_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON omni_routing_agent TO nx_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON omni_routing_cycle TO nx_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON omni_agent_status TO nx_app;
