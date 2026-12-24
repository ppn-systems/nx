// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Routing;

namespace Nx.Application.Omnichannel.Routing;

/// <summary>Atomic claim of an unassigned conversation (self-claim and first-replier assignment).</summary>
internal static class ConversationClaim
{
    /// <summary>
    /// Assigns <paramref name="memberId"/> to an unassigned conversation under the inbox advisory lock.
    /// Returns <see cref="OpStatus.Conflict"/> when someone else won the race.
    /// </summary>
    public static async Task<OpStatus> TryClaimAsync(
        IConversationStore conversations,
        IAutoAssignStore routing,
        OrganizationId organizationId,
        ConversationRecord conversation,
        MemberId memberId,
        CancellationToken ct)
    {
        if (conversation.State != ConversationState.Open)
        {
            bool updated = await conversations
                .SetConversationAssigneesAsync(organizationId, conversation.Id, [memberId.Value], memberId, ct)
                .ConfigureAwait(false);
            return updated ? OpStatus.Ok : OpStatus.NotFound;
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
            return OpStatus.Ok;
        }

        ConversationRecord? current = await conversations.GetConversationAsync(organizationId, conversation.Id, ct).ConfigureAwait(false);
        if (current is null)
        {
            return OpStatus.NotFound;
        }

        for (int i = 0; i < current.AssigneeMemberIds.Count; i++)
        {
            if (current.AssigneeMemberIds[i] == memberId.Value)
            {
                return OpStatus.Ok;
            }
        }

        return OpStatus.Conflict;
    }
}
