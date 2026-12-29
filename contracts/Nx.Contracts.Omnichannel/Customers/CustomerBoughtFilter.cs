// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Customers;

/// <summary>Whether the book asks for customers who bought, meaning who have a won deal.</summary>
public enum CustomerBoughtFilter : byte
{
    /// <summary>Both.</summary>
    Any = 0,

    /// <summary>Only customers with a won deal.</summary>
    Bought = 1,

    /// <summary>Only customers without one.</summary>
    NotBought = 2,
}
