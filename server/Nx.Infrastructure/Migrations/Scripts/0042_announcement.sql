-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Announcements to everybody in an organization, who closed or confirmed them, and their push rows.
-- started_at and finished_at record that the Host handled the start and the end, so each happens once across restarts.

CREATE TABLE IF NOT EXISTS announcement (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    id                  uuid NOT NULL,
    author_member_id    uuid NOT NULL,
    title               text NOT NULL,
    body                text NOT NULL,
    level               smallint NOT NULL, -- 1 normal, 2 important
    starts_at           timestamptz NOT NULL,
    ends_at             timestamptz NOT NULL,
    withdrawn_at        timestamptz NULL,
    started_at          timestamptz NULL,
    finished_at         timestamptz NULL,
    created_at          timestamptz NOT NULL,
    updated_at          timestamptz NOT NULL,
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, author_member_id) REFERENCES member (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_announcement_ends
    ON announcement (organization_id, ends_at DESC, id DESC);

ALTER TABLE announcement ENABLE ROW LEVEL SECURITY;
ALTER TABLE announcement FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_announcement_organization_isolation ON announcement;
CREATE POLICY nx_announcement_organization_isolation ON announcement
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON announcement TO nx_app;

CREATE TABLE IF NOT EXISTS announcement_receipt (
    organization_id     uuid NOT NULL,
    announcement_id     uuid NOT NULL,
    member_id           uuid NOT NULL,
    created_at          timestamptz NOT NULL,
    PRIMARY KEY (organization_id, announcement_id, member_id),
    FOREIGN KEY (organization_id, announcement_id) REFERENCES announcement (organization_id, id) ON DELETE CASCADE,
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_announcement_receipt_member
    ON announcement_receipt (organization_id, member_id);

ALTER TABLE announcement_receipt ENABLE ROW LEVEL SECURITY;
ALTER TABLE announcement_receipt FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_announcement_receipt_organization_isolation ON announcement_receipt;
CREATE POLICY nx_announcement_receipt_organization_isolation ON announcement_receipt
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON announcement_receipt TO nx_app;

-- An announcement's push has no room and no message.
ALTER TABLE notification_outbox ALTER COLUMN room_id DROP NOT NULL;
ALTER TABLE notification_outbox ALTER COLUMN seq DROP NOT NULL;
ALTER TABLE notification_outbox ADD COLUMN IF NOT EXISTS announcement_id uuid NULL;
ALTER TABLE notification_outbox DROP CONSTRAINT IF EXISTS fk_notification_outbox_announcement;
ALTER TABLE notification_outbox ADD CONSTRAINT fk_notification_outbox_announcement
    FOREIGN KEY (organization_id, announcement_id) REFERENCES announcement (organization_id, id) ON DELETE CASCADE;
ALTER TABLE notification_outbox DROP CONSTRAINT IF EXISTS ck_notification_outbox_subject;
ALTER TABLE notification_outbox ADD CONSTRAINT ck_notification_outbox_subject
    CHECK (announcement_id IS NOT NULL OR (room_id IS NOT NULL AND seq IS NOT NULL));

CREATE INDEX IF NOT EXISTS ix_notification_outbox_announcement
    ON notification_outbox (organization_id, announcement_id)
    WHERE announcement_id IS NOT NULL;
