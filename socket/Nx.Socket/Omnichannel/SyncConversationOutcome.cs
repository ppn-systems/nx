// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Omnichannel;

/// <summary>
/// Client outcome of <c>SyncConversation</c>.
/// </summary>
public sealed record SyncConversationOutcome(
    OpStatus Status,
    Guid ConversationId,
    bool HasMore,
    long Cursor,
    IReadOnlyList<ChannelMessageSnapshot> Messages)
{
    /// <summary>Gets a value indicating whether the sync succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
