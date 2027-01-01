// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.People;

/// <summary>What the numbered pages of the list of people are ordered by. Empty values come last in both directions.</summary>
public enum PeopleSort : byte
{
    /// <summary>The name.</summary>
    Name = 0,

    /// <summary>The department of the record.</summary>
    Department = 1,

    /// <summary>The day work began.</summary>
    StartDate = 2,

    /// <summary>The last time the account was seen.</summary>
    LastSignIn = 3,
}
