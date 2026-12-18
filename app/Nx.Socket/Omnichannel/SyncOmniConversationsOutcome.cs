// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Omnichannel;

/// <summary>
/// Client outcome of <c>SyncOmniConversations</c>.
/// </summary>
public sealed record SyncOmniConversationsOutcome(
    OpStatus Status,
    IReadOnlyList<OmniConversationSnapshot> Conversations)
{
    /// <summary>Gets a value indicating whether the sync succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
