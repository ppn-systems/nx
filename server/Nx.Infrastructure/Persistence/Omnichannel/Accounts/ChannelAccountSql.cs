// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Accounts;

/// <summary>Hand-written PostgreSQL statements for channel accounts and their session material.</summary>
internal static class ChannelAccountSql
{
    private const string AccountColumns = $"""
        organization_id, id, channel_kind, display_name, external_account_uid, state, state_reason, egress_proxy_id,
               created_by_member_id, created_at, updated_at, last_connected_at, manager_member_id, down_since,
        {ChannelAccountHealthSqlColumns.UnservedSince} AS unserved_since
        """;

    internal const string UpsertChannelAccount = $"""
        INSERT INTO omni_channel_account (
            organization_id, id, channel_kind, display_name, external_account_uid, state, state_reason,
            created_by_member_id, created_at, updated_at)
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $9)
        ON CONFLICT (organization_id, id) DO UPDATE
            SET display_name = EXCLUDED.display_name,
                updated_at = EXCLUDED.updated_at
        RETURNING {AccountColumns};
        """;

    internal const string FindChannelAccountByExternalUid = $"""
        SELECT {AccountColumns}
        FROM omni_channel_account
        WHERE organization_id = $1 AND channel_kind = $2 AND external_account_uid = $3;
        """;

    internal const string GetChannelAccount = $"""
        SELECT {AccountColumns}
        FROM omni_channel_account
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string ListChannelAccounts = $"""
        SELECT {AccountColumns}
        FROM omni_channel_account
        WHERE organization_id = $1
        ORDER BY created_at, id;
        """;

    internal const string SetChannelAccountState = $"""
        UPDATE omni_channel_account
        SET state = $3,
            state_reason = $4,
            updated_at = now(),
            last_connected_at = CASE WHEN $3 = {ChannelAccountStateActive} THEN now() ELSE last_connected_at END,
            down_since = CASE $3 {ChannelAccountHealthSqlColumns.DownSinceArms} END,
            served_at = CASE $3 {ChannelAccountHealthSqlColumns.ServedAtArms} END
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string TryExpireChannelAccount = $"""
        UPDATE omni_channel_account
        SET state = $3::smallint,
            state_reason = $4,
            updated_at = now(),
            down_since = CASE $3::smallint {ChannelAccountHealthSqlColumns.DownSinceArms} END,
            served_at = CASE $3::smallint {ChannelAccountHealthSqlColumns.ServedAtArms} END
        WHERE organization_id = $1 AND id = $2 AND state = {ChannelAccountStateActive}
          AND last_connected_at IS NOT DISTINCT FROM $5::timestamptz;
        """;

    internal const string MarkChannelAccountsServed = """
        UPDATE omni_channel_account
        SET served_at = now()
        WHERE organization_id = $1 AND id = ANY($2);
        """;

    internal const string LockChannelAccountManager = """
        SELECT manager_member_id
        FROM omni_channel_account
        WHERE organization_id = $1 AND id = $2
        FOR UPDATE;
        """;

    internal const string SetChannelAccountManager = """
        UPDATE omni_channel_account
        SET manager_member_id = $3,
            updated_at = now()
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string SaveSessionMaterial = """
        UPDATE omni_channel_account
        SET session_material_encrypted = $3,
            external_account_uid = $4,
            display_name = $5,
            updated_at = now()
        WHERE organization_id = $1 AND id = $2;
        """;

    internal const string GetSessionMaterial = """
        SELECT session_material_encrypted
        FROM omni_channel_account
        WHERE organization_id = $1 AND id = $2;
        """;
}
