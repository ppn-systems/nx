// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Contracts.Omnichannel.Accounts;

/// <summary>What the server lets agents do with channel polls.</summary>
[Flags]
public enum ChannelPollFeatures : byte
{
    /// <summary>Polls are shown, nothing more.</summary>
    None = 0,

    /// <summary>An agent may ask for the results of a poll.</summary>
    Read = 1,

    /// <summary>An agent may vote, end and create polls.</summary>
    Act = 2,
}
