-- Copyright (c) 2026 PPN Systems. All rights reserved.
-- Licensed under the Business Source License 1.1. See LICENSE in the repository root.
-- What an administrator needs to see a channel that is down: since when, and whether a connector serves the account.
-- No index, no backfill (the table has forced row security), and the account NOTIFY trigger does not list these columns.

ALTER TABLE omni_channel_account ADD COLUMN IF NOT EXISTS down_since timestamptz NULL;
ALTER TABLE omni_channel_account ADD COLUMN IF NOT EXISTS served_at timestamptz NULL;

COMMENT ON COLUMN omni_channel_account.down_since IS
    'Since when the account is degraded or needs a new login; NULL while it is active or disconnected. Kept by the statements that write state.';
COMMENT ON COLUMN omni_channel_account.served_at IS
    'When a connector last said that it serves this account. Never part of the account NOTIFY trigger.';
