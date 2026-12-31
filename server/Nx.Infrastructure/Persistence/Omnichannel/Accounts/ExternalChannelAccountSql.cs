// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Omnichannel.Accounts;

/// <summary>
/// SQL for <see cref="PostgresExternalChannelAccountResolver"/>. The registry has no row-level security; this is a global
/// read that returns ids only, like the registry listings in <c>ChannelRegistrySql</c>.
/// </summary>
internal static class ExternalChannelAccountSql
{
    internal const string FindByExternalUid = """
        SELECT channel_account_id, organization_id
        FROM omni_channel_account_registry
        WHERE channel_kind = $1::smallint AND external_account_uid = $2::text;
        """;
}
