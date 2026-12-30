// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Contracts.Identity.StaffRecords;

/// <summary>Which people to list by how they sign in.</summary>
public enum PeopleSignInFilter : byte
{
    /// <summary>Everybody.</summary>
    All = 0,

    /// <summary>No account.</summary>
    NoSignIn = 1,

    /// <summary>Enabled, and never signed in or still on the temporary password.</summary>
    NotYetIn = 2,

    /// <summary>The account is disabled.</summary>
    Locked = 3,

    /// <summary>Enabled, without a live session, last seen more than 30 days ago.</summary>
    Unseen30Days = 4,

    /// <summary>Enabled, without a live session, last seen more than 90 days ago.</summary>
    Unseen90Days = 5,

    /// <summary>A role ends within 7 days.</summary>
    RoleEnding = 6,

    /// <summary>Holds a role of the administrator tier or above.</summary>
    Elevated = 7,
}
