// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Polls;

/// <summary>Where one poll act stands. Also stored, so a value is never renumbered.</summary>
public enum ChannelPollActionStatus : byte
{
    /// <summary>Asked for, with no answer yet.</summary>
    Pending = 0,

    /// <summary>The provider did it.</summary>
    Done = 1,

    /// <summary>The provider refused it with an error code.</summary>
    Refused = 2,

    /// <summary>The provider throttled the account.</summary>
    Blocked = 3,

    /// <summary>It left and nothing says whether the provider did it. Never repeated.</summary>
    Unknown = 4,

    /// <summary>Its time ran out before anything was sent.</summary>
    Expired = 5,

    /// <summary>It failed before anything was sent.</summary>
    NotStarted = 6,

    /// <summary>The poll was not what the agent saw, so no vote was sent.</summary>
    Changed = 7,
}
