// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Deals;

/// <summary>How a deal stands. Won and lost are outcomes, never steps.</summary>
public enum DealOutcome : byte
{
    /// <summary>The deal is being worked on.</summary>
    Open = 0,

    /// <summary>The customer ordered.</summary>
    Won = 1,

    /// <summary>The customer did not order.</summary>
    Lost = 2,
}
