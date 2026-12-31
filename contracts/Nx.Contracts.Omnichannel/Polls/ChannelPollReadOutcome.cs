// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Polls;

/// <summary>How a provider read of a poll finished.</summary>
public enum ChannelPollReadOutcome : byte
{
    /// <summary>The results were stored.</summary>
    Ok = 1,

    /// <summary>The read was refused by a rate rule and may be asked again later.</summary>
    Throttled = 2,

    /// <summary>The read failed or expired; nothing was stored.</summary>
    Failed = 3,
}
