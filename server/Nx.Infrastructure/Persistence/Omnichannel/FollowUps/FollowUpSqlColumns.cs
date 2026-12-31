// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Infrastructure.Persistence.Omnichannel.FollowUps;

/// <summary>The columns of a follow-up, in the order <c>FollowUpSessionQueries.ReadAsync</c> reads them.</summary>
internal static class FollowUpSqlColumns
{
    internal const string FollowUp = """
        id, contact_id, conversation_id, kind, note, due_at, member_id, created_by_member_id, created_at, version, done_at, done_by_member_id
        """;
}
