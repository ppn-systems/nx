// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;

namespace Nx.Abstractions.Omnichannel;

/// <summary>Read-side synchronization of the omnichannel conversation list and of one conversation's messages.</summary>
public interface IConversationSyncService
{
    /// <summary>Synchronizes the caller's conversation list.</summary>
    Task<SyncOmniConversationsResult> SyncConversationsAsync(RequestContext context, int limit, CancellationToken ct = default);

    /// <summary>Synchronizes messages of one conversation after a sequence.</summary>
    Task<SyncOmniConversationResult> SyncConversationAsync(
        RequestContext context,
        Guid conversationId,
        long afterSeq,
        int limit,
        CancellationToken ct = default);
}
