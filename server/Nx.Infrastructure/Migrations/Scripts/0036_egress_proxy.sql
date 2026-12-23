-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- Egress proxies of an organization, and the one a channel account sends its provider traffic through.
-- omni_channel_account.proxy_url was never written by any code; it is dropped, not migrated.

CREATE TABLE IF NOT EXISTS omni_egress_proxy (
    organization_id         uuid NOT NULL REFERENCES organization(id),
    id                      uuid NOT NULL,
    name                    text NOT NULL,
    kind                    smallint NOT NULL,
    host                    text NOT NULL,
    port                    integer NOT NULL,
    credentials_encrypted   bytea NULL,
    revision                integer NOT NULL DEFAULT 1,
    checked_at              timestamptz NULL,
    check_outcome           smallint NOT NULL DEFAULT 0,
    created_at              timestamptz NOT NULL DEFAULT now(),
    updated_at              timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (organization_id, id)
);

ALTER TABLE omni_egress_proxy ENABLE ROW LEVEL SECURITY;
ALTER TABLE omni_egress_proxy FORCE ROW LEVEL SECURITY;
DROP POLICY IF EXISTS nx_omni_egress_proxy_organization_isolation ON omni_egress_proxy;
CREATE POLICY nx_omni_egress_proxy_organization_isolation ON omni_egress_proxy
    FOR ALL TO PUBLIC
    USING (organization_id = current_setting('nx.organization_id')::uuid)
    WITH CHECK (organization_id = current_setting('nx.organization_id')::uuid);
GRANT SELECT, INSERT, UPDATE, DELETE ON omni_egress_proxy TO nx_app;

ALTER TABLE omni_channel_account DROP COLUMN IF EXISTS proxy_url;
ALTER TABLE omni_channel_account ADD COLUMN IF NOT EXISTS egress_proxy_id uuid NULL;
ALTER TABLE omni_channel_account DROP CONSTRAINT IF EXISTS fk_omni_channel_account_egress_proxy;
ALTER TABLE omni_channel_account ADD CONSTRAINT fk_omni_channel_account_egress_proxy
    FOREIGN KEY (organization_id, egress_proxy_id) REFERENCES omni_egress_proxy (organization_id, id);

CREATE INDEX IF NOT EXISTS ix_omni_channel_account_egress_proxy
    ON omni_channel_account (organization_id, egress_proxy_id)
    WHERE egress_proxy_id IS NOT NULL;

-- A changed assignment is a change of the account that managers see.
DROP TRIGGER IF EXISTS trg_omni_channel_account_notify ON omni_channel_account;
CREATE TRIGGER trg_omni_channel_account_notify
    AFTER UPDATE OF state, state_reason, display_name, manager_member_id, egress_proxy_id ON omni_channel_account
    FOR EACH ROW EXECUTE FUNCTION nx_omni_notify_account();
