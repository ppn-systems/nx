// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Conversations;

/// <summary>
/// Whether an omnichannel conversation is a one-to-one thread or a multi-party group. Values are persisted
/// (<c>omni_conversation.kind</c>); never renumber.
/// </summary>
public enum ChannelConversationKind : byte
{
    /// <summary>One customer, one thread.</summary>
    Direct = 0,

    /// <summary>A multi-party group the connected account belongs to.</summary>
    Group = 1,
}
