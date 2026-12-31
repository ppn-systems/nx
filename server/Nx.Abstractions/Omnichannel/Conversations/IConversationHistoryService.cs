// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;

namespace Nx.Abstractions.Omnichannel.Conversations;

/// <summary>Loads older history of one conversation: stored rows first, then one provider fetch when nothing older is stored.</summary>
public interface IConversationHistoryService
{
    /// <summary>Loads stored messages with <c>seq &lt; beforeSeq</c> or queues one provider history fetch when none exist.</summary>
    Task<LoadOlderHistoryResult> LoadOlderAsync(
        RequestContext context,
        Guid conversationId,
        long beforeSeq,
        int limit,
        CancellationToken ct);
}
