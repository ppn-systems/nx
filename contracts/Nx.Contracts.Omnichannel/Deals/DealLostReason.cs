// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Deals;

/// <summary>Why a deal was lost.</summary>
public enum DealLostReason : byte
{
    /// <summary>The deal is not lost.</summary>
    None = 0,

    /// <summary>The price.</summary>
    Price = 1,

    /// <summary>The customer does not want to buy now.</summary>
    NotNow = 2,

    /// <summary>The customer bought somewhere else.</summary>
    BoughtElsewhere = 3,

    /// <summary>The customer stopped answering.</summary>
    NoAnswer = 4,

    /// <summary>Another reason.</summary>
    Other = 5,

    /// <summary>Closed by a contact merge, because the surviving contact had its own open deal. No client sends it, and figures leave it out.</summary>
    Merged = 6,
}
