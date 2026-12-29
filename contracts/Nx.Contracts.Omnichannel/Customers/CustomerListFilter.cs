// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Omnichannel.Customers;

/// <summary>Which of the customers in care a list asks for.</summary>
public enum CustomerListFilter : byte
{
    /// <summary>Every customer in care.</summary>
    All = 0,

    /// <summary>An open follow-up that was due before now.</summary>
    Overdue = 1,

    /// <summary>An open follow-up due from now to the end of the caller's day.</summary>
    Today = 2,

    /// <summary>An open deal and no open follow-up.</summary>
    WithoutFollowUp = 3,
}
