-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Push outbox wake-up: one nx_push notification per organization per INSERT statement instead of one per row.
-- The payload is the organization id only; the push worker claims whatever is due for that organization.
CREATE OR REPLACE FUNCTION nx_notify_push() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    PERFORM pg_notify('nx_push', inserted.organization_id::text)
    FROM (SELECT DISTINCT organization_id FROM inserted_rows) AS inserted;
    RETURN NULL;
END;
$$;

DROP TRIGGER IF EXISTS trg_notification_outbox_notify ON notification_outbox;
CREATE TRIGGER trg_notification_outbox_notify
    AFTER INSERT ON notification_outbox
    REFERENCING NEW TABLE AS inserted_rows
    FOR EACH STATEMENT EXECUTE FUNCTION nx_notify_push();
