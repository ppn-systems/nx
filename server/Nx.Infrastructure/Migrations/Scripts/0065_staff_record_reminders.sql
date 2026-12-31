-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Hidden reminders of staff records (prompt 716). What is due is computed on read; a row only says which due date was
-- hidden and when it comes back. It names no member and goes with its record.

CREATE TABLE IF NOT EXISTS staff_record_reminder (
    organization_id uuid     NOT NULL,
    record_id       uuid     NOT NULL,
    kind            smallint NOT NULL,
    due_date        date     NOT NULL,
    return_date     date     NOT NULL,
    PRIMARY KEY (organization_id, record_id, kind),
    FOREIGN KEY (organization_id, record_id) REFERENCES staff_record (organization_id, id) ON DELETE CASCADE
);

ALTER TABLE staff_record_reminder ENABLE ROW LEVEL SECURITY;
ALTER TABLE staff_record_reminder FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_staff_record_reminder_organization_isolation ON staff_record_reminder;
CREATE POLICY nx_staff_record_reminder_organization_isolation ON staff_record_reminder
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON staff_record_reminder TO nx_app;
