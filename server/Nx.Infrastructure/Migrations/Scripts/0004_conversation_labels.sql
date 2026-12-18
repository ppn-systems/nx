-- Migration 0004: Per-Member Personal Conversation Labels & Room Assignments (with forced RLS)

CREATE TABLE IF NOT EXISTS conversation_label (
    organization_id uuid NOT NULL,
    member_id       uuid NOT NULL,
    id              uuid NOT NULL,
    name            text NOT NULL,
    color_index     smallint NOT NULL DEFAULT 0,
    sort_order      integer NOT NULL DEFAULT 0,
    updated_at      timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id),
    UNIQUE (organization_id, member_id, id),
    FOREIGN KEY (organization_id, member_id) REFERENCES member (organization_id, id) ON DELETE CASCADE,
    CHECK (color_index BETWEEN 0 AND 7),
    CHECK (sort_order >= 0)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_conversation_label_name
    ON conversation_label (organization_id, member_id, lower(name));

CREATE INDEX IF NOT EXISTS ix_conversation_label_member_sort
    ON conversation_label (organization_id, member_id, sort_order, name);

CREATE TABLE IF NOT EXISTS conversation_room_label (
    organization_id uuid NOT NULL,
    member_id       uuid NOT NULL,
    label_id        uuid NOT NULL,
    room_id         uuid NOT NULL,
    assigned_at     timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, member_id, label_id, room_id),
    FOREIGN KEY (organization_id, member_id, label_id) REFERENCES conversation_label (organization_id, member_id, id) ON DELETE CASCADE,
    FOREIGN KEY (organization_id, room_id, member_id) REFERENCES room_member (organization_id, room_id, member_id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS ix_conversation_room_label_by_room
    ON conversation_room_label (organization_id, member_id, room_id);

ALTER TABLE conversation_label ENABLE ROW LEVEL SECURITY;
ALTER TABLE conversation_label FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_conversation_label_org_isolation ON conversation_label;
CREATE POLICY nx_conversation_label_org_isolation ON conversation_label
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

ALTER TABLE conversation_room_label ENABLE ROW LEVEL SECURITY;
ALTER TABLE conversation_room_label FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_conversation_room_label_org_isolation ON conversation_room_label;
CREATE POLICY nx_conversation_room_label_org_isolation ON conversation_room_label
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);

GRANT SELECT, INSERT, UPDATE, DELETE ON conversation_label, conversation_room_label TO nx_app;
