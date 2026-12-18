// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;

namespace Nx.Socket.Omnichannel;

/// <summary>
/// Client outcome of <c>SyncOmniConversation</c>.
/// </summary>
public sealed record SyncOmniConversationOutcome(
    OpStatus Status,
    Guid ConversationId,
    long HeadSeq,
    bool Limited,
    IReadOnlyList<OmniMessageSnapshot> Messages)
{
    /// <summary>Gets a value indicating whether the sync succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}
