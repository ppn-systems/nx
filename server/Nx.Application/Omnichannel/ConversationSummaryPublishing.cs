// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;

namespace Nx.Application.Omnichannel;

/// <summary>
/// The "read the conversation summary, publish it" core shared by the plain realtime publishers. It holds no
/// <c>try</c>/<c>catch</c>: every caller keeps its own failure, cancellation and logging policy.
/// </summary>
internal static class ConversationSummaryPublishing
{
    /// <summary>
    /// Reads the summary of one conversation (read position of <see cref="MemberId.Empty"/>) and publishes
    /// <c>ConversationChanged</c> to its audience; publishes nothing when the conversation no longer exists.
    /// </summary>
    internal static async Task PublishChangedAsync(
        IConversationStore conversations,
        IConversationRealtimeNotifier realtime,
        OrganizationId organizationId,
        Guid conversationId,
        CancellationToken ct)
    {
        ConversationSummary? summary = await conversations
            .GetConversationSummaryAsync(organizationId, MemberId.Empty, conversationId, ct)
            .ConfigureAwait(false);
        if (summary is not null)
        {
            await realtime.PublishConversationChangedAsync(organizationId, summary, ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Reads the summaries of many conversations in one batch statement and returns them in the order of
    /// <paramref name="conversationIds"/> (each id once); ids without a row are skipped.
    /// </summary>
    internal static async Task<IReadOnlyList<ConversationSummary>> ReadInOrderAsync(
        IInboxStore inbox,
        OrganizationId organizationId,
        IReadOnlyList<Guid> conversationIds,
        CancellationToken ct)
    {
        if (conversationIds.Count == 0)
        {
            return [];
        }

        IReadOnlyList<ConversationSummary> rows = await inbox
            .ListConversationSummariesAsync(organizationId, MemberId.Empty, conversationIds, ct)
            .ConfigureAwait(false);
        Dictionary<Guid, ConversationSummary> byId = new(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            byId[rows[i].Conversation.Id] = rows[i];
        }

        List<ConversationSummary> ordered = new(byId.Count);
        for (int i = 0; i < conversationIds.Count; i++)
        {
            if (byId.Remove(conversationIds[i], out ConversationSummary? summary))
            {
                ordered.Add(summary);
            }
        }

        return ordered;
    }
}
