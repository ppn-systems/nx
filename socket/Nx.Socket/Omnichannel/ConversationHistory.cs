// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;

namespace Nx.Socket.Omnichannel;

/// <summary>
/// Client outcome of <c>LoadOlderConversationHistory</c>.
/// </summary>
public sealed record ConversationHistoryOutcome(
    OpStatus Status,
    Guid ConversationId,
    ConversationHistoryLoadState State,
    Guid CommandId,
    IReadOnlyList<ChannelMessageSnapshot> Messages)
{
    /// <summary>Gets a value indicating whether the request succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>
/// Client snapshot of the push that reports a provider history fetch finished.
/// </summary>
public sealed record ConversationHistoryFetchFinishedSnapshot(Guid CommandId, ConversationHistoryFetchOutcome Outcome);
