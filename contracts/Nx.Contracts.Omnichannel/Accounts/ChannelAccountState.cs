// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Accounts;

/// <summary>
/// Connection health of a channel account.
/// </summary>
public enum ChannelAccountState : byte
{
    /// <summary>Connection is being established.</summary>
    Connecting = 1,

    /// <summary>Connected and healthy.</summary>
    Active = 2,

    /// <summary>Connected with delivery problems.</summary>
    Degraded = 3,

    /// <summary>Session expired; the account must be logged in again.</summary>
    NeedsRelogin = 4,

    /// <summary>Administratively disabled.</summary>
    Disabled = 5,
}
