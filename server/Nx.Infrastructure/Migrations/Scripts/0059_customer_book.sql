-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- The book of all customers: details a member records about a customer, who added a customer by hand, and the time of the
-- newest message of a customer's conversations, kept on the contact so that the book can be read in that order.

ALTER TABLE omni_contact
    ADD COLUMN IF NOT EXISTS birth_day            smallint    NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS birth_month          smallint    NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS birth_year           smallint    NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS email                text        NOT NULL DEFAULT '',
    ADD COLUMN IF NOT EXISTS gender               smallint    NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS details_version      bigint      NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS created_by_member_id uuid        NULL,
    ADD COLUMN IF NOT EXISTS last_message_at      timestamptz NULL,
    -- The name as the book orders and searches it. A column and not an expression index: under row-level security a clause
    -- that calls a function which is not leakproof is never an index condition.
    -- Cut to what a page cursor carries (CustomerBookRules.NameKeyLength).
    ADD COLUMN IF NOT EXISTS name_folded          text        GENERATED ALWAYS AS (left(lower(nx_unaccent(display_name)), 200)) STORED;

-- A trigger and not the statements that append: every writer of a conversation is covered, a contact merge that moves
-- conversations too, and a release that does not know the column. It takes the contact after the conversation, the lock
-- order every writer has.
CREATE OR REPLACE FUNCTION nx_omni_contact_last_message() RETURNS trigger
    LANGUAGE plpgsql AS $$
BEGIN
    UPDATE omni_contact
    SET last_message_at = NEW.last_message_at
    WHERE organization_id = NEW.organization_id AND id = NEW.contact_id
      AND (last_message_at IS NULL OR last_message_at < NEW.last_message_at);
    RETURN NULL;
END
$$;

DROP TRIGGER IF EXISTS trg_omni_conversation_contact_last_message ON omni_conversation;
CREATE TRIGGER trg_omni_conversation_contact_last_message
    AFTER INSERT OR UPDATE OF last_message_at, contact_id ON omni_conversation
    FOR EACH ROW
    WHEN (NEW.last_message_at IS NOT NULL)
    EXECUTE FUNCTION nx_omni_contact_last_message();

-- The conversations that exist now. Both tables are FORCE ROW LEVEL SECURITY and a migration sets no organization: lift
-- FORCE for this one cross-organization write and restore it at once (same transaction, as 0033 does).
ALTER TABLE omni_contact NO FORCE ROW LEVEL SECURITY;
ALTER TABLE omni_conversation NO FORCE ROW LEVEL SECURITY;
UPDATE omni_contact AS c
SET last_message_at = n.last_message_at
FROM (SELECT organization_id, contact_id, max(last_message_at) AS last_message_at
      FROM omni_conversation
      GROUP BY organization_id, contact_id) AS n
WHERE c.organization_id = n.organization_id AND c.id = n.contact_id AND n.last_message_at IS NOT NULL;
ALTER TABLE omni_contact FORCE ROW LEVEL SECURITY;
ALTER TABLE omni_conversation FORCE ROW LEVEL SECURITY;

-- One index per order the book is read in by the contact's own columns, each walked in both directions.
CREATE INDEX IF NOT EXISTS ix_omni_contact_book_message
    ON omni_contact (organization_id, last_message_at, id)
    WHERE merged_into_id IS NULL AND erased_at IS NULL;

CREATE INDEX IF NOT EXISTS ix_omni_contact_book_name
    ON omni_contact (organization_id, name_folded, id)
    WHERE merged_into_id IS NULL AND erased_at IS NULL;

CREATE INDEX IF NOT EXISTS ix_omni_contact_book_added
    ON omni_contact (organization_id, created_at, id)
    WHERE merged_into_id IS NULL AND erased_at IS NULL;

-- The book leaves groups out, and asks of each contact whether a conversation of theirs is one.
CREATE INDEX IF NOT EXISTS ix_omni_conversation_group_contact
    ON omni_conversation (organization_id, contact_id) WHERE kind = 1;
