// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Context;

namespace Nx.Abstractions.Omnichannel;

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
