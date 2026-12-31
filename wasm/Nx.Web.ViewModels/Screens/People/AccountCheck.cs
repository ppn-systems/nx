// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.People;

/// <summary>Which accounts of the administrative member list need a look; <see cref="All"/> leaves none out.</summary>
public enum AccountCheck
{
    /// <summary>Every account.</summary>
    All = 0,

    /// <summary>Enabled accounts that never signed in or still have the temporary password.</summary>
    NotYetIn,

    /// <summary>Enabled accounts that signed in, have no live session and were last seen more than 30 days ago.</summary>
    Unseen30Days,

    /// <summary>Enabled accounts that signed in, have no live session and were last seen more than 90 days ago.</summary>
    Unseen90Days,

    /// <summary>Accounts with a role that ends within 7 days.</summary>
    RoleEnding,

    /// <summary>Accounts holding a role of the administrator tier or above.</summary>
    Elevated,
}
