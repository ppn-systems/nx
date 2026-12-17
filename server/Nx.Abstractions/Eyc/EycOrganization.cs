// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Abstractions.Eyc;

/// <summary>
/// Organization registration record returned by EYC.
/// </summary>
public sealed record EycOrganization
{
    /// <summary>External EYC organization identifier.</summary>
    public required string EycOrganizationId { get; init; }

    /// <summary>Registration status.</summary>
    public required EycOrganizationStatus Status { get; init; }

    /// <summary>Registered display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Deployment topology mode.</summary>
    public required EycDeploymentMode Mode { get; init; }

    /// <summary>Home server identifier when hosted on SaaS.</summary>
    public string? HomeServerId { get; init; }

    /// <summary>Plan entitlements.</summary>
    public required EycEntitlements Entitlements { get; init; }

    /// <summary>Optional license expiration timestamp (UTC).</summary>
    public DateTimeOffset? ExpiresAt { get; init; }

    /// <summary>Timestamp when EYC issued this assertion (UTC).</summary>
    public DateTimeOffset IssuedAt { get; init; }
}
