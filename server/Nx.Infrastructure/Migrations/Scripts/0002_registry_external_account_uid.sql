-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Apache License, Version 2.0.
--
-- Registry -> provider account uid, so an inbound webhook that knows only a provider id (a Facebook Page id) can find
-- the owning organization and channel account without an organization context.
--
-- No backfill: omni_channel_account is FORCE ROW LEVEL SECURITY and a migration has no nx.organization_id, so existing
-- rows cannot be read here. This is irrelevant: the lookup only queries channel_kind = 2 (FacebookPage) and no such row
-- exists before this migration. The trigger below fills the column for every account written afterwards.
-- The column holds a public provider identifier (a Page id), not PII; it is read only by ExternalChannelAccountSql.

ALTER TABLE omni_channel_account_registry ADD COLUMN IF NOT EXISTS external_account_uid text NULL;

-- One Facebook Page belongs to at most one organization across the deployment. Scoped to kind 2 so two organizations
-- can still each connect the same Zalo uid (ux_omni_channel_account_external allows that per organization).
CREATE UNIQUE INDEX IF NOT EXISTS ux_omni_registry_facebook_page
    ON omni_channel_account_registry (external_account_uid)
    WHERE channel_kind = 2 AND external_account_uid IS NOT NULL;

CREATE OR REPLACE FUNCTION nx_omni_registry_sync_external_uid()
RETURNS trigger
LANGUAGE plpgsql
SECURITY DEFINER
SET search_path = public, pg_temp
AS $$
BEGIN
    UPDATE omni_channel_account_registry
       SET external_account_uid = NEW.external_account_uid
     WHERE organization_id = NEW.organization_id
       AND channel_account_id = NEW.id;
    RETURN NULL;
END;
$$;

REVOKE ALL ON FUNCTION nx_omni_registry_sync_external_uid() FROM PUBLIC;

DROP TRIGGER IF EXISTS trg_omni_channel_account_registry_uid ON omni_channel_account;
CREATE TRIGGER trg_omni_channel_account_registry_uid
    AFTER INSERT OR UPDATE OF external_account_uid ON omni_channel_account
    FOR EACH ROW EXECUTE FUNCTION nx_omni_registry_sync_external_uid();
