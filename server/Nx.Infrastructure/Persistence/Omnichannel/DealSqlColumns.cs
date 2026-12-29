// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Omnichannel;

/// <summary>The columns of a deal, in the order <c>DealSessionQueries.ReadAsync</c> reads them.</summary>
internal static class DealSqlColumns
{
    internal const string Deal = """
        id, contact_id, stage_id, need, amount, outcome, lost_reason, opened_by, channel_account_id, opened_at, changed_at, closed_at, closed_by, version
        """;
}
