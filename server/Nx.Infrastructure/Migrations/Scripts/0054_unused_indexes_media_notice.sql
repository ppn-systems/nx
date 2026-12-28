-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Indexes that writes paid for and no statement needs: ix_omni_contact_display_name_trgm was a second copy of
-- ix_omni_contact_name_trgm, member_role's primary key starts with the columns of ix_member_role_lookup, the inbox order is served by
-- ix_omni_conversation_inbox, and the retention purge by ix_message_unpurged_expired.

DROP INDEX IF EXISTS ix_omni_contact_display_name_trgm;
DROP INDEX IF EXISTS ix_member_role_lookup;
DROP INDEX IF EXISTS ix_omni_conversation_recent;
DROP INDEX IF EXISTS ix_omni_conversation_keyset;
DROP INDEX IF EXISTS ix_message_expires;

-- Events with a file to fetch are told a second time, on their own channel and with the account, so that a connector does not
-- wake for every customer message. nx_omni_inbound stays as it is: the Host, and a connector of an older release, listen to it.
CREATE OR REPLACE FUNCTION nx_omni_notify_media() RETURNS trigger
    LANGUAGE plpgsql AS $$
BEGIN
    PERFORM pg_notify(
        'nx_omni_media',
        NEW.organization_id::text || ':' || NEW.id::text || ':' || NEW.channel_account_id::text);
    RETURN NULL;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_inbound_event_media_notify ON omni_inbound_event;
CREATE TRIGGER trg_omni_inbound_event_media_notify
    AFTER INSERT ON omni_inbound_event
    FOR EACH ROW
    WHEN (jsonb_path_exists(NEW.payload, '$.attachments[*].sourceUrl'))
    EXECUTE FUNCTION nx_omni_notify_media();
