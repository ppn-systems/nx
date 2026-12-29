-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Deals of customers: the steps an organization names, one row per deal and one row per change of step. No row is inserted
-- here: an organization gets its first steps at their first use, and existing customers get no deal.

CREATE TABLE IF NOT EXISTS omni_deal_stage (
    organization_id     uuid        NOT NULL REFERENCES organization(id),
    id                  uuid        NOT NULL,
    name                text        NOT NULL,
    name_folded         text        GENERATED ALWAYS AS (lower(nx_unaccent(name))) STORED,
    color_argb          bigint      NOT NULL DEFAULT 0,
    sort_order          integer     NOT NULL DEFAULT 0,
    archived            boolean     NOT NULL DEFAULT false,
    created_at          timestamptz NOT NULL,
    updated_at          timestamptz NOT NULL,
    PRIMARY KEY (organization_id, id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_deal_stage_name_active
    ON omni_deal_stage (organization_id, name_folded) WHERE NOT archived;

-- outcome: 0 open, 1 won, 2 lost. opened_by NULL = opened by the system. amount is whole dong.
CREATE TABLE IF NOT EXISTS omni_deal (
    organization_id     uuid        NOT NULL REFERENCES organization(id),
    id                  uuid        NOT NULL,
    contact_id          uuid        NOT NULL,
    stage_id            uuid        NOT NULL,
    channel_account_id  uuid        NOT NULL,
    need                text        NOT NULL DEFAULT '',
    amount              bigint      NULL CHECK (amount BETWEEN 0 AND 1000000000000),
    outcome             smallint    NOT NULL DEFAULT 0,
    lost_reason         smallint    NOT NULL DEFAULT 0,
    opened_by           uuid        NULL,
    closed_by           uuid        NULL,
    opened_at           timestamptz NOT NULL,
    changed_at          timestamptz NOT NULL,
    closed_at           timestamptz NULL,
    version             bigint      NOT NULL DEFAULT 1,
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, contact_id) REFERENCES omni_contact (organization_id, id),
    FOREIGN KEY (organization_id, stage_id) REFERENCES omni_deal_stage (organization_id, id),
    FOREIGN KEY (organization_id, channel_account_id) REFERENCES omni_channel_account (organization_id, id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_deal_open
    ON omni_deal (organization_id, contact_id) WHERE outcome = 0;

CREATE INDEX IF NOT EXISTS ix_omni_deal_contact
    ON omni_deal (organization_id, contact_id, closed_at DESC);

CREATE INDEX IF NOT EXISTS ix_omni_deal_stage_open
    ON omni_deal (organization_id, stage_id) WHERE outcome = 0;

CREATE TABLE IF NOT EXISTS omni_deal_step (
    organization_id     uuid        NOT NULL REFERENCES organization(id),
    id                  uuid        NOT NULL,
    deal_id             uuid        NOT NULL,
    stage_id            uuid        NOT NULL,
    member_id           uuid        NULL,
    changed_at          timestamptz NOT NULL,
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, deal_id) REFERENCES omni_deal (organization_id, id),
    FOREIGN KEY (organization_id, stage_id) REFERENCES omni_deal_stage (organization_id, id)
);

ALTER TABLE omni_deal_stage ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_deal_stage FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_deal_stage_organization_isolation ON omni_deal_stage;
CREATE POLICY nx_omni_deal_stage_organization_isolation ON omni_deal_stage
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON omni_deal_stage TO nx_app;

ALTER TABLE omni_deal ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_deal FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_deal_organization_isolation ON omni_deal;
CREATE POLICY nx_omni_deal_organization_isolation ON omni_deal
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON omni_deal TO nx_app;

ALTER TABLE omni_deal_step ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_deal_step FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_deal_step_organization_isolation ON omni_deal_step;
CREATE POLICY nx_omni_deal_step_organization_isolation ON omni_deal_step
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT ON omni_deal_step TO nx_app;
