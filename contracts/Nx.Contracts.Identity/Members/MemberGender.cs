// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.Members;

/// <summary>
/// Optional self-reported gender on a member profile.
/// </summary>
public enum MemberGender : byte
{
    /// <summary>Not specified.</summary>
    Unspecified = 0,

    /// <summary>Male.</summary>
    Male = 1,

    /// <summary>Female.</summary>
    Female = 2,

    /// <summary>Other.</summary>
    Other = 3,
}
