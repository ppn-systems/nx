// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;

namespace Nx.Abstractions.Omnichannel.Conversations;

/// <summary>Read-side synchronization of the omnichannel conversation list and of one conversation's messages.</summary>
public interface IConversationSyncService
{
    /// <summary>Synchronizes the caller's conversation list.</summary>
    Task<SyncConversationsResult> SyncConversationsAsync(RequestContext context, int limit, CancellationToken ct = default);

    /// <summary>Reads one conversation the caller may see, with the caller's own read position.</summary>
    Task<GetConversationResult> GetConversationAsync(RequestContext context, Guid conversationId, CancellationToken ct = default);

    /// <summary>Synchronizes the state of one conversation's messages after a change cursor.</summary>
    Task<SyncConversationResult> SyncConversationAsync(
        RequestContext context,
        Guid conversationId,
        long afterModSeq,
        int limit,
        CancellationToken ct = default);

    /// <summary>Reads the people who have written in one group conversation, derived from stored inbound group messages.</summary>
    Task<GroupParticipantsResult> GetGroupParticipantsAsync(RequestContext context, Guid conversationId, CancellationToken ct = default);
}
