// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Routing;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Application.Omnichannel.Routing;

/// <summary>Atomic claim of an unassigned conversation (self-claim and first-replier assignment).</summary>
internal static class ConversationClaim
{
    /// <summary>
    /// Assigns <paramref name="memberId"/> to an unassigned conversation under the inbox advisory lock.
    /// Returns <see cref="OpStatus.Conflict"/> when someone else won the race, and the assignees the claim replaced, or
    /// <see langword="null"/> when it changed none.
    /// </summary>
    public static async Task<(OpStatus Status, IReadOnlyList<Guid>? Replaced)> TryClaimAsync(
        IConversationStore conversations,
        IAutoAssignStore routing,
        OrganizationId organizationId,
        ConversationRecord conversation,
        MemberId memberId,
        CancellationToken ct)
    {
        if (conversation.State != ConversationState.Open)
        {
            IReadOnlyList<Guid>? replaced = await conversations
                .SetConversationAssigneesAsync(organizationId, conversation.Id, [memberId.Value], memberId, ct)
                .ConfigureAwait(false);
            return (replaced is null ? OpStatus.NotFound : OpStatus.Ok, replaced);
        }

        AutoAssignRequest request = new()
        {
            Mode = RoutingMode.RoundRobin,
            Candidates = [memberId.Value],
            StickyMemberId = memberId.Value,
            ActingMemberId = memberId.Value,
        };

        AutoAssignResult result = await routing
            .TryAutoAssignAsync(organizationId, conversation.Id, request, ct)
            .ConfigureAwait(false);
        if (result.AssignedMemberId is not null)
        {
            // The first assignment takes an unassigned conversation only, so it replaced nobody.
            return (OpStatus.Ok, []);
        }

        ConversationRecord? current = await conversations.GetConversationAsync(organizationId, conversation.Id, ct).ConfigureAwait(false);
        if (current is null)
        {
            return (OpStatus.NotFound, null);
        }

        for (int i = 0; i < current.AssigneeMemberIds.Count; i++)
        {
            if (current.AssigneeMemberIds[i] == memberId.Value)
            {
                return (OpStatus.Ok, null);
            }
        }

        return (OpStatus.Conflict, null);
    }
}
