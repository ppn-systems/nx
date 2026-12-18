// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Omnichannel;

/// <summary>Agent-facing lifecycle state of an omnichannel conversation.</summary>
public enum ConversationState : short
{
    /// <summary>Awaiting or in agent handling.</summary>
    Open = 1,

    /// <summary>Waiting on the customer or a follow-up.</summary>
    Pending = 2,

    /// <summary>Closed; reopens on the next inbound message.</summary>
    Resolved = 3,
}
