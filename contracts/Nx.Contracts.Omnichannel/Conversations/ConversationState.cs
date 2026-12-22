// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Conversations;

/// <summary>
/// Lifecycle state of an omnichannel conversation.
/// </summary>
public enum ConversationState : byte
{
    /// <summary>Awaiting handling.</summary>
    Open = 1,

    /// <summary>Waiting on the customer or a follow-up.</summary>
    Pending = 2,

    /// <summary>Handled and closed.</summary>
    Resolved = 3,
}
