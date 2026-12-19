-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
-- Append-only record of which privacy-notice version each member acknowledged, and when (PDP consent proof).
CREATE TABLE IF NOT EXISTS member_privacy_ack (
    organization_id  uuid        NOT NULL,
    member_id        uuid        NOT NULL,
    notice_version   integer     NOT NULL CHECK (notice_version > 0),
    acknowledged_at  timestamptz NOT NULL,
    PRIMARY KEY (organization_id, member_id, notice_version),
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id)
);

ALTER TABLE member_privacy_ack ENABLE ROW LEVEL SECURITY;
ALTER TABLE member_privacy_ack FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_member_privacy_ack_org_isolation ON member_privacy_ack;
CREATE POLICY nx_member_privacy_ack_org_isolation ON member_privacy_ack
    FOR ALL TO PUBLIC
    USING (organization_id = NULLIF(current_setting('nx.organization_id', true), '')::uuid)
    WITH CHECK (organization_id = NULLIF(current_setting('nx.organization_id', true), '')::uuid);

GRANT SELECT, INSERT ON member_privacy_ack TO nx_app;
