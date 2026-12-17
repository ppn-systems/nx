// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace Nx.Abstractions.Identity;

/// <summary>
/// Command for first-run server bootstrap of an organization and its initial owner account.
/// </summary>
public sealed record BootstrapOrganizationCommand
{
    /// <summary>Unique URL-safe organization slug.</summary>
    public required string OrganizationSlug { get; init; }

    /// <summary>Organization display name.</summary>
    public required string OrganizationName { get; init; }

    /// <summary>Initial owner email address.</summary>
    public required string OwnerEmail { get; init; }

    /// <summary>Initial owner display name.</summary>
    public required string OwnerDisplayName { get; init; }

    /// <summary>Initial owner password.</summary>
    public required string OwnerPassword { get; init; }

    /// <summary>Optional allowed Google Workspace domains.</summary>
    public IReadOnlyList<string> AllowedGoogleDomains { get; init; } = [];

    /// <summary>Optional allowed Microsoft Entra tenant IDs.</summary>
    public IReadOnlyList<string> AllowedEntraTenants { get; init; } = [];
}
