// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Domain.Identifiers;

namespace Nx.Application.Omnichannel;

/// <summary>
/// The core of "tell those who lost a conversation", shared by the realtime publishers. Like
/// <see cref="ConversationSummaryPublishing"/> it holds no <c>try</c>/<c>catch</c>.
/// </summary>
internal static class ConversationRemovalPublishing
{
    internal static async Task PublishAsync(
        IConversationStore conversations,
        IConversationRealtimeNotifier realtime,
        OrganizationId organizationId,
        Guid conversationId,
        IReadOnlyList<Guid> replacedAssigneeMemberIds,
        CancellationToken ct)
    {
        if (await realtime
            .PublishConversationRemovedAsync(organizationId, conversationId, replacedAssigneeMemberIds, ct)
            .ConfigureAwait(false))
        {
            // Two changes crossed: the removal can have arrived after the conversation was given back.
            await ConversationSummaryPublishing.PublishChangedAsync(conversations, realtime, organizationId, conversationId, ct).ConfigureAwait(false);
        }
    }
}
