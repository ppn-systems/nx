-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- PDP data-subject rights: erased flags, and the request queue for member export / member erasure / contact erasure.
-- The queue stores ids, enums, counters and timestamps only (never names, e-mails, confirmations or error text).

ALTER TABLE member ADD COLUMN IF NOT EXISTS erased_at timestamptz NULL;
ALTER TABLE omni_contact ADD COLUMN IF NOT EXISTS erased_at timestamptz NULL;
ALTER TABLE organization ADD COLUMN IF NOT EXISTS legal_hold boolean NOT NULL DEFAULT false;

-- kind: 1 export, 2 member erasure, 3 contact erasure.
-- status: 1 queued, 2 running, 3 completed, 4 failed, 5 expired, 6 blocked (legal hold).
CREATE TABLE IF NOT EXISTS data_subject_request (
    organization_id    uuid        NOT NULL REFERENCES organization (id),
    id                 uuid        NOT NULL,
    kind               smallint    NOT NULL,
    subject_member_id  uuid        NULL,
    subject_contact_id uuid        NULL,
    status             smallint    NOT NULL,
    phase              smallint    NOT NULL DEFAULT 0,
    requested_by       uuid        NOT NULL,
    requested_at       timestamptz NOT NULL,
    due_at             timestamptz NOT NULL,
    attempts           smallint    NOT NULL DEFAULT 0,
    next_attempt_at    timestamptz NOT NULL,
    locked_until       timestamptz NULL,
    started_at         timestamptz NULL,
    completed_at       timestamptz NULL,
    expires_at         timestamptz NULL,
    result_object_id   uuid        NULL,
    result_size_bytes  bigint      NOT NULL DEFAULT 0,
    failure_code       smallint    NULL,
    message_count      bigint      NOT NULL DEFAULT 0,
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, subject_member_id) REFERENCES member (organization_id, id),
    FOREIGN KEY (organization_id, subject_contact_id) REFERENCES omni_contact (organization_id, id),
    CONSTRAINT ck_dsr_subject CHECK (
        (kind IN (1, 2) AND subject_member_id IS NOT NULL AND subject_contact_id IS NULL)
        OR (kind = 3 AND subject_contact_id IS NOT NULL AND subject_member_id IS NULL))
);

-- At most one active request per kind and subject: the create-idempotency key.
CREATE UNIQUE INDEX IF NOT EXISTS ux_dsr_active
    ON data_subject_request (organization_id, kind, COALESCE(subject_member_id, subject_contact_id))
    WHERE status IN (1, 2);

CREATE INDEX IF NOT EXISTS ix_dsr_due
    ON data_subject_request (organization_id, status, next_attempt_at);

CREATE INDEX IF NOT EXISTS ix_dsr_requested
    ON data_subject_request (organization_id, requested_at DESC);

ALTER TABLE data_subject_request ENABLE ROW LEVEL SECURITY;
ALTER TABLE data_subject_request FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_data_subject_request_org_isolation ON data_subject_request;
CREATE POLICY nx_data_subject_request_org_isolation ON data_subject_request
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

-- No DELETE: the queue is the compliance record.
GRANT SELECT, INSERT, UPDATE ON data_subject_request TO nx_app;
