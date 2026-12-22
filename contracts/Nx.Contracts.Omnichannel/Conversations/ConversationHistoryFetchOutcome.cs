// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Conversations;

/// <summary>How a provider history fetch finished.</summary>
public enum ConversationHistoryFetchOutcome : byte
{
    /// <summary>At least one older row was stored.</summary>
    Loaded = 1,

    /// <summary>The provider had nothing older to add.</summary>
    Exhausted = 2,

    /// <summary>The fetch was refused by a rate rule and may be retried later.</summary>
    Throttled = 3,

    /// <summary>The fetch failed, was disabled or expired.</summary>
    Failed = 4,
}
