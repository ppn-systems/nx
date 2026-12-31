// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Web.ViewModels.Screens.AuditLog;

/// <summary>A ready question of the audit page. Each one stands for one or more actions.</summary>
public enum AuditQuestion
{
    /// <summary>No ready question.</summary>
    None = 0,

    /// <summary>Failed sign-ins and lockouts.</summary>
    SignIns = 1,

    /// <summary>Changes to roles and permissions.</summary>
    Roles = 2,

    /// <summary>Locked and erased accounts.</summary>
    Accounts = 3,

    /// <summary>Read-only oversee reads.</summary>
    Oversee = 4,

    /// <summary>Channel account administration.</summary>
    Channels = 5,
}
