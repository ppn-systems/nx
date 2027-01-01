// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Omnichannel.Conversations;

/// <summary>
/// Client outcome of <c>SyncConversations</c>.
/// </summary>
public sealed record SyncConversationsOutcome(
    OpStatus Status,
    IReadOnlyList<ConversationSnapshot> Conversations)
{
    /// <summary>Gets a value indicating whether the sync succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
