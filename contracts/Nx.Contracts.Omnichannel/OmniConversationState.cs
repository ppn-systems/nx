// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Contracts.Omnichannel;

/// <summary>
/// Lifecycle state of an omnichannel conversation.
/// </summary>
public enum OmniConversationState : byte
{
    /// <summary>Awaiting handling.</summary>
    Open = 1,

    /// <summary>Waiting on the customer or a follow-up.</summary>
    Pending = 2,

    /// <summary>Handled and closed.</summary>
    Resolved = 3,
}
