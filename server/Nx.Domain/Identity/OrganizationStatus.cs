// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

namespace Nx.Domain.Identity;

/// <summary>
/// Lifecycle state of an organization tenant in Nx.
/// </summary>
public enum OrganizationStatus : short
{
    /// <summary>Organization is active and allows sign-in and messaging.</summary>
    Active = 1,

    /// <summary>Organization is suspended; existing sessions must be revoked.</summary>
    Suspended = 2,

    /// <summary>Organization is offboarding pending archival/deletion.</summary>
    Offboarding = 3,
}
