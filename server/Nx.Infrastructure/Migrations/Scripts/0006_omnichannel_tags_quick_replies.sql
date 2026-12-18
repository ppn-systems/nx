-- Migration 0006: Omnichannel conversation tags and quick replies (with topics).
-- Every table carries organization_id first in its primary key and is protected by forced RLS.
-- Tags are a catalog plus a join table (never an array on omni_conversation) so rename/archive stay consistent.
-- Idempotent: safe to apply more than once.

-- ============================================================================
-- 1. Conversation tags
-- ============================================================================

-- A tag name is unique per organization on its folded (lower-cased, unaccented) form among non-archived tags.
CREATE TABLE IF NOT EXISTS omni_tag (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    id                  uuid NOT NULL,
    name                text NOT NULL,
    name_folded         text GENERATED ALWAYS AS (lower(nx_unaccent(name))) STORED,
    color_argb          bigint NOT NULL DEFAULT 0,
    sort_order          integer NOT NULL DEFAULT 0,
    archived            boolean NOT NULL DEFAULT false,
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    created_by          uuid NULL,
    PRIMARY KEY (organization_id, id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_tag_name_active
    ON omni_tag (organization_id, name_folded) WHERE NOT archived;

CREATE TABLE IF NOT EXISTS omni_conversation_tag (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    conversation_id     uuid NOT NULL,
    tag_id              uuid NOT NULL,
    added_by            uuid NULL,
    added_at            timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, conversation_id, tag_id),
    FOREIGN KEY (organization_id, conversation_id) REFERENCES omni_conversation (organization_id, id),
    FOREIGN KEY (organization_id, tag_id) REFERENCES omni_tag (organization_id, id)
);

CREATE INDEX IF NOT EXISTS ix_omni_conversation_tag_tag
    ON omni_conversation_tag (organization_id, tag_id);

-- ============================================================================
-- 2. Quick replies and topics
-- ============================================================================

CREATE TABLE IF NOT EXISTS omni_quick_reply_topic (
    organization_id     uuid NOT NULL REFERENCES organization(id),
    id                  uuid NOT NULL,
    name                text NOT NULL,
    color_argb          bigint NOT NULL DEFAULT 0,
    sort_order          integer NOT NULL DEFAULT 0,
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id)
);

-- scope: 1 organization, 2 personal. Deleting a topic nulls topic_id in the store (same transaction).
CREATE TABLE IF NOT EXISTS omni_quick_reply (
    organization_id         uuid NOT NULL REFERENCES organization(id),
    id                      uuid NOT NULL,
    scope                   smallint NOT NULL,
    owner_member_id         uuid NULL,
    topic_id                uuid NULL,
    shortcut                text NOT NULL,
    shortcut_folded         text GENERATED ALWAYS AS (lower(shortcut)) STORED,
    title                   text NOT NULL,
    title_folded            text GENERATED ALWAYS AS (lower(nx_unaccent(title))) STORED,
    body                    text NOT NULL,
    attachment_object_ids   uuid[] NOT NULL DEFAULT '{}',
    send_immediately        boolean NOT NULL DEFAULT false,
    sort_order              integer NOT NULL DEFAULT 0,
    created_at              timestamptz NOT NULL DEFAULT now(),
    updated_at              timestamptz NOT NULL DEFAULT now(),
    updated_by              uuid NULL,
    PRIMARY KEY (organization_id, id),
    FOREIGN KEY (organization_id, topic_id) REFERENCES omni_quick_reply_topic (organization_id, id),
    CONSTRAINT ck_omni_quick_reply_scope CHECK (
        (scope = 1 AND owner_member_id IS NULL) OR (scope = 2 AND owner_member_id IS NOT NULL))
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_quick_reply_org_shortcut
    ON omni_quick_reply (organization_id, shortcut_folded) WHERE scope = 1;

CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_quick_reply_personal_shortcut
    ON omni_quick_reply (organization_id, owner_member_id, shortcut_folded) WHERE scope = 2;

CREATE INDEX IF NOT EXISTS ix_omni_quick_reply_title_trgm
    ON omni_quick_reply USING GIN (title_folded gin_trgm_ops);

-- ============================================================================
-- 3. Forced row-level security
-- ============================================================================

ALTER TABLE omni_tag ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_tag FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_tag_org_isolation ON omni_tag;
CREATE POLICY nx_omni_tag_org_isolation ON omni_tag
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_conversation_tag ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_conversation_tag FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_conversation_tag_org_isolation ON omni_conversation_tag;
CREATE POLICY nx_omni_conversation_tag_org_isolation ON omni_conversation_tag
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_quick_reply_topic ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_quick_reply_topic FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_quick_reply_topic_org_isolation ON omni_quick_reply_topic;
CREATE POLICY nx_omni_quick_reply_topic_org_isolation ON omni_quick_reply_topic
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE omni_quick_reply ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_quick_reply FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_quick_reply_org_isolation ON omni_quick_reply;
CREATE POLICY nx_omni_quick_reply_org_isolation ON omni_quick_reply
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

-- ============================================================================
-- 4. Runtime application role grants
-- ============================================================================

GRANT SELECT, INSERT, UPDATE, DELETE ON
    omni_tag,
    omni_conversation_tag,
    omni_quick_reply_topic,
    omni_quick_reply
TO nx_app;
