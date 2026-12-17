// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Application.Identity;

/// <summary>
/// Verdict returned by <see cref="CachingTenantRegistryDecorator.EvaluateExistingSessionAsync"/>.
/// </summary>
public enum RegistrySessionVerdict
{
    /// <summary>Tenant registry confirmed organization and account are active.</summary>
    Allowed = 1,

    /// <summary>Tenant registry was transiently unavailable, but the last known good assertion is within outage grace.</summary>
    AllowedViaGrace = 2,

    /// <summary>Organization or account is suspended or disabled.</summary>
    Suspended = 3,

    /// <summary>Organization or account is not registered.</summary>
    NotRegistered = 4,

    /// <summary>Organization license expired.</summary>
    Expired = 5,

    /// <summary>Tenant registry is unavailable and outage grace has expired or does not exist.</summary>
    Unavailable = 6,
}
