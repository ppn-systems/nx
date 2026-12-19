-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Omnichannel contact merge (prompt 159): ids-only merge log, lookup index for chain collapse. Idempotent.
CREATE TABLE IF NOT EXISTS omni_contact_merge_log (
    organization_id  uuid NOT NULL REFERENCES organization(id),
    id               uuid NOT NULL,
    survivor_id      uuid NOT NULL,
    merged_id        uuid NOT NULL,
    actor_member_id  uuid NULL,
    identity_ids     uuid[] NOT NULL DEFAULT '{}',
    conversation_ids uuid[] NOT NULL DEFAULT '{}',
    created_at       timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, survivor_id) REFERENCES omni_contact (organization_id, id),
    FOREIGN KEY (organization_id, merged_id) REFERENCES omni_contact (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_omni_contact_merge_log_survivor
    ON omni_contact_merge_log (organization_id, survivor_id);

CREATE INDEX IF NOT EXISTS ix_omni_contact_merged_into
    ON omni_contact (organization_id, merged_into_id)
    WHERE merged_into_id IS NOT NULL;

ALTER TABLE omni_contact_merge_log ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_contact_merge_log FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_contact_merge_log_org_isolation ON omni_contact_merge_log;
CREATE POLICY nx_omni_contact_merge_log_org_isolation ON omni_contact_merge_log
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

-- Append-only: nothing updates or deletes merge-log rows (an unmerge follow-up reads them).
GRANT SELECT, INSERT ON omni_contact_merge_log TO nx_app;
