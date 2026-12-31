// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Omnichannel.Accounts;

/// <summary>
/// Hand-written PostgreSQL statements for the global (no row-level security) registries: channel accounts and
/// organization ids. All three are allowlisted in the tenant isolation guard test.
/// </summary>
internal static class ChannelRegistrySql
{
    internal const string ListRegisteredChannelAccounts = """
        SELECT channel_account_id, organization_id
        FROM omni_channel_account_registry
        WHERE channel_kind = $1
        ORDER BY created_at, channel_account_id;
        """;

    internal const string ListOrganizationIds = """
        SELECT id
        FROM organization
        ORDER BY id;
        """;

    internal const string InsertRegistryRow = """
        INSERT INTO omni_channel_account_registry (channel_account_id, organization_id, channel_kind)
        VALUES ($1, $2, $3)
        ON CONFLICT (channel_account_id) DO NOTHING;
        """;
}
