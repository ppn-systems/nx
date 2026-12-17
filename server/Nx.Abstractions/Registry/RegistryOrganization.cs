// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;

namespace Nx.Abstractions.Registry;

/// <summary>
/// Organization registration record returned by the tenant registry.
/// </summary>
public sealed record RegistryOrganization
{
    /// <summary>External tenant registry organization identifier.</summary>
    public required string RegistryOrganizationId { get; init; }

    /// <summary>Registration status.</summary>
    public required RegistryOrganizationStatus Status { get; init; }

    /// <summary>Registered display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Deployment topology mode.</summary>
    public required RegistryDeploymentMode Mode { get; init; }

    /// <summary>Home server identifier when hosted on SaaS.</summary>
    public string? HomeServerId { get; init; }

    /// <summary>Plan entitlements.</summary>
    public required RegistryEntitlements Entitlements { get; init; }

    /// <summary>Optional license expiration timestamp (UTC).</summary>
    public DateTimeOffset? ExpiresAt { get; init; }

    /// <summary>Timestamp when the tenant registry issued this assertion (UTC).</summary>
    public DateTimeOffset IssuedAt { get; init; }
}
