-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Several pipelines, each with its own steps. No row is written here. A step without a pipeline belongs to the organization's
-- first one, and stays stored that way: the steps of before, and those the previous release still adds, need no rewrite.
-- The first pipeline's row is added at its first use.

-- The contact first, as a running writer locks it before its deals and steps.
LOCK TABLE omni_contact IN EXCLUSIVE MODE;

-- owner_member_id NULL = a shared pipeline. name_scope is what a name is unique within: the zero id for shared ones, the
-- owner for a personal one. A pipeline whose owner was erased keeps its scope, so its name can stay as it was.
CREATE TABLE IF NOT EXISTS omni_deal_pipeline (
    organization_id     uuid        NOT NULL REFERENCES organization(id),
    id                  uuid        NOT NULL,
    name                text        NOT NULL,
    name_folded         text        GENERATED ALWAYS AS (lower(nx_unaccent(name))) STORED,
    name_scope          uuid        NOT NULL,
    owner_member_id     uuid        NULL,
    for_everybody       boolean     NOT NULL DEFAULT false,
    is_first            boolean     NOT NULL DEFAULT false,
    is_default          boolean     NOT NULL DEFAULT false,
    sort_order          integer     NOT NULL DEFAULT 0,
    archived            boolean     NOT NULL DEFAULT false,
    created_at          timestamptz NOT NULL,
    updated_at          timestamptz NOT NULL,
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, owner_member_id) REFERENCES member (organization_id, id),
    CONSTRAINT ck_omni_deal_pipeline_default
        CHECK (NOT is_default OR (owner_member_id IS NULL AND for_everybody AND NOT archived))
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_deal_pipeline_name_active
    ON omni_deal_pipeline (organization_id, name_scope, name_folded) WHERE NOT archived;
CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_deal_pipeline_first
    ON omni_deal_pipeline (organization_id) WHERE is_first;
CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_deal_pipeline_default
    ON omni_deal_pipeline (organization_id) WHERE is_default;

-- Who may use a shared pipeline that is not for everybody.
CREATE TABLE IF NOT EXISTS omni_deal_pipeline_member (
    organization_id     uuid        NOT NULL REFERENCES organization(id),
    pipeline_id         uuid        NOT NULL,
    member_id           uuid        NOT NULL,
    PRIMARY KEY (organization_id, pipeline_id, member_id),
    FOREIGN KEY (organization_id, pipeline_id) REFERENCES omni_deal_pipeline (organization_id, id),
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_omni_deal_pipeline_member_member
    ON omni_deal_pipeline_member (organization_id, member_id);

ALTER TABLE omni_deal_stage ADD COLUMN IF NOT EXISTS pipeline_id uuid NULL;
ALTER TABLE omni_deal_stage DROP CONSTRAINT IF EXISTS fk_omni_deal_stage_pipeline;
ALTER TABLE omni_deal_stage ADD CONSTRAINT fk_omni_deal_stage_pipeline
    FOREIGN KEY (organization_id, pipeline_id) REFERENCES omni_deal_pipeline (organization_id, id);

-- Names of active steps are unique within a pipeline now. The new index is looser than the old one, so the previous release
-- still works beside it.
CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_deal_stage_pipeline_name_active
    ON omni_deal_stage (organization_id, (COALESCE(pipeline_id, '00000000-0000-0000-0000-000000000000'::uuid)), name_folded)
    WHERE NOT archived;
DROP INDEX IF EXISTS ux_omni_deal_stage_name_active;

-- The deals closed lately, newest first.
CREATE INDEX IF NOT EXISTS ix_omni_deal_closed
    ON omni_deal (organization_id, outcome, (date_trunc('milliseconds', closed_at, 'UTC')) DESC, id DESC) WHERE outcome <> 0;

ALTER TABLE omni_deal_pipeline ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_deal_pipeline FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_deal_pipeline_organization_isolation ON omni_deal_pipeline;
CREATE POLICY nx_omni_deal_pipeline_organization_isolation ON omni_deal_pipeline
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON omni_deal_pipeline TO nx_app;

ALTER TABLE omni_deal_pipeline_member ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_deal_pipeline_member FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_deal_pipeline_member_organization_isolation ON omni_deal_pipeline_member;
CREATE POLICY nx_omni_deal_pipeline_member_organization_isolation ON omni_deal_pipeline_member
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON omni_deal_pipeline_member TO nx_app;
