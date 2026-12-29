// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Customers;

/// <summary>What the book of customers is ordered by. A customer without a value comes last in both directions.</summary>
public enum CustomerBookOrder : byte
{
    /// <summary>The newest message of any conversation of the customer. Newest first only.</summary>
    LastMessage = 0,

    /// <summary>The name, without accents.</summary>
    Name = 1,

    /// <summary>How many deals were won. Zero is a value, not a missing one.</summary>
    TimesBought = 2,

    /// <summary>When the last deal was won.</summary>
    LastPurchase = 3,

    /// <summary>When the customer was added.</summary>
    Added = 4,
}
