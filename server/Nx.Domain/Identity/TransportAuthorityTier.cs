// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Identity;

/// <summary>
/// Coarse Nalix transport authority tiers mapped directly onto <c>Nalix.Abstractions.Security.PermissionLevel</c>.
/// </summary>
public enum TransportAuthorityTier : byte
{
    /// <summary>Restricted guest with explicit room invites only.</summary>
    Guest = 25,

    /// <summary>Read-only member (cannot post messages).</summary>
    ReadOnly = 50,

    /// <summary>Standard authenticated member or omnichannel agent.</summary>
    User = 100,

    /// <summary>Elevated supervisor or audited oversee reader.</summary>
    Supervisor = 175,

    /// <summary>Organization administrator.</summary>
    TenantAdministrator = 200,

    /// <summary>System-wide operator.</summary>
    SystemAdministrator = 225,

    /// <summary>Organization owner with highest authority.</summary>
    Owner = 255,
}
