// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Routing;

/// <summary>
/// Whether agent presence affects automatic distribution.
/// </summary>
public enum OnlinePolicy : byte
{
    /// <summary>Presence is ignored.</summary>
    IgnoreOnline = 1,
    /// <summary>Only online agents receive conversations.</summary>
    OnlineOnly = 2,
    /// <summary>Online agents are preferred; others are used as fallback.</summary>
    PreferOnline = 3,
}
