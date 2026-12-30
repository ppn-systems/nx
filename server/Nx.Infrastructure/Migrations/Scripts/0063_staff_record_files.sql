-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Files of staff records (prompt 714): one row per paper. The bytes are the storage object (purpose 8); its size and type
-- live there. The name is personal data and lives only here.

CREATE TABLE IF NOT EXISTS staff_record_file (
    organization_id uuid        NOT NULL,
    id              uuid        NOT NULL,
    record_id       uuid        NOT NULL,
    object_id       uuid        NOT NULL,
    kind            smallint    NOT NULL,
    name            text        NOT NULL DEFAULT '',
    contract_row_id uuid        NULL,
    event_row_id    uuid        NULL,
    uploader_id     uuid        NOT NULL,
    created_at      timestamptz NOT NULL,
    version         bigint      NOT NULL DEFAULT 1,
    PRIMARY KEY (organization_id, id),
    UNIQUE (organization_id, object_id),
    CHECK (contract_row_id IS NULL OR event_row_id IS NULL),
    FOREIGN KEY (organization_id, record_id) REFERENCES staff_record (organization_id, id),
    FOREIGN KEY (organization_id, object_id) REFERENCES storage_object (organization_id, id),
    FOREIGN KEY (organization_id, record_id, contract_row_id)
        REFERENCES staff_contract (organization_id, record_id, id) ON DELETE SET NULL (contract_row_id),
    FOREIGN KEY (organization_id, record_id, event_row_id)
        REFERENCES staff_event (organization_id, record_id, id) ON DELETE SET NULL (event_row_id)
);

CREATE INDEX IF NOT EXISTS ix_staff_record_file_record
    ON staff_record_file (organization_id, record_id, created_at DESC, id DESC);

-- For the two ON DELETE SET NULL keys: deleting a contract row or an event must not read the whole table.
CREATE INDEX IF NOT EXISTS ix_staff_record_file_contract_row
    ON staff_record_file (organization_id, record_id, contract_row_id) WHERE contract_row_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_staff_record_file_event_row
    ON staff_record_file (organization_id, record_id, event_row_id) WHERE event_row_id IS NOT NULL;

ALTER TABLE staff_record_file ENABLE ROW LEVEL SECURITY;
ALTER TABLE staff_record_file FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_staff_record_file_organization_isolation ON staff_record_file;
CREATE POLICY nx_staff_record_file_organization_isolation ON staff_record_file
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON staff_record_file TO nx_app;
