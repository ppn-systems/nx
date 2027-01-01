// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Domain.Identity.Organizations;

/// <summary>
/// Lifecycle state of an organization tenant in Nx.
/// </summary>
public enum OrganizationStatus : short
{
    /// <summary>Organization is active and allows sign-in and messaging.</summary>
    Active = 1,

    /// <summary>Organization is suspended; existing sessions must be revoked.</summary>
    Suspended = 2,
}
