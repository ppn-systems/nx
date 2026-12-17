// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Abstractions.Eyc;

/// <summary>
/// Registration status of an organization in EYC.
/// </summary>
public enum EycOrganizationStatus
{
    /// <summary>Organization is registered and active.</summary>
    Registered = 1,

    /// <summary>Organization is suspended.</summary>
    Suspended = 2,

    /// <summary>Organization is not registered.</summary>
    NotRegistered = 3,

    /// <summary>Organization license has expired.</summary>
    Expired = 4,
}
