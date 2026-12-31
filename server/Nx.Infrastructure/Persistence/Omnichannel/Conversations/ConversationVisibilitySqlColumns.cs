// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using static Nx.Infrastructure.Persistence.SqlEnumValues;

namespace Nx.Infrastructure.Persistence.Omnichannel.Conversations;

/// <summary>
/// The one SQL form of which conversations a member without the assign permission sees, shared by the inbox and the list of
/// customers. It reads <c>omni_conversation</c> aliased <c>c</c> with the member in <c>$2</c>.
/// </summary>
internal static class ConversationVisibilitySqlColumns
{
    internal const string RoutingJoin = """
        LEFT JOIN omni_routing_settings AS rs
          ON rs.organization_id = c.organization_id AND rs.channel_account_id = c.channel_account_id
        """;

    internal const string VisibleToMember = $"""
        (COALESCE(rs.visibility, {VisibilityModeAll}) = {VisibilityModeAll}
         OR c.assignee_member_ids @> ARRAY[$2::uuid]
         OR (COALESCE(rs.visibility, {VisibilityModeAll}) = {VisibilityModeAssignedAndUnassigned} AND cardinality(c.assignee_member_ids) = 0))
        """;
}
