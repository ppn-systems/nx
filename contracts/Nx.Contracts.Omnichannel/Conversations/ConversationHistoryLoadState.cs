// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Conversations;

/// <summary>The state a load-older-history request ended in.</summary>
public enum ConversationHistoryLoadState : byte
{
    /// <summary>At least one stored older row was returned.</summary>
    Messages = 1,

    /// <summary>Nothing older is stored and a provider fetch was queued or is already in flight.</summary>
    Fetching = 2,

    /// <summary>Nothing older is stored and the per-conversation gate refused a new provider fetch.</summary>
    Throttled = 3,

    /// <summary>Nothing older is stored and the capability, kind or account state forbids a provider fetch.</summary>
    Unavailable = 4,
}
