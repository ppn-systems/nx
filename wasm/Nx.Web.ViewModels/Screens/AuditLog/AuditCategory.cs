// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.AuditLog;

/// <summary>The mark an audit entry carries.</summary>
public enum AuditCategory
{
    /// <summary>No group fits; the page says "other".</summary>
    None,

    /// <summary>Sign-in and session security.</summary>
    Security,

    /// <summary>The same group for an entry that asks for no second look: a sign-in that succeeded.</summary>
    RoutineSecurity,

    /// <summary>Who may do what.</summary>
    Access,

    /// <summary>Personal data was read, changed, exported or erased.</summary>
    Data,
}
