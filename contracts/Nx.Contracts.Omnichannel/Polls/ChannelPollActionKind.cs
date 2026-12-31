// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Polls;

/// <summary>What an agent asks the provider to do with a poll.</summary>
public enum ChannelPollActionKind : byte
{
    /// <summary>Set the whole choice of the connected account.</summary>
    Vote = 1,

    /// <summary>End a poll of the connected account.</summary>
    End = 2,

    /// <summary>Create a poll in a group.</summary>
    Create = 3,
}
