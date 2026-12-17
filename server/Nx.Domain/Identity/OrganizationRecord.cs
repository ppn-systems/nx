// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity;

/// <summary>
/// Organization tenant record.
/// </summary>
public sealed record OrganizationRecord
{
    /// <summary>Organization identifier.</summary>
    public required OrganizationId Id { get; init; }

    /// <summary>Unique URL-safe organization slug.</summary>
    public required string Slug { get; init; }

    /// <summary>Display name of the organization.</summary>
    public required string Name { get; init; }

    /// <summary>Lifecycle status.</summary>
    public required OrganizationStatus Status { get; init; }

    /// <summary>Monotonic RBAC permission epoch bumped when organization roles change.</summary>
    public int PermissionEpoch { get; init; } = 1;

    /// <summary>Allowed Google Workspace domains (`hd` claim) when domain-restricted.</summary>
    public IReadOnlyList<string> AllowedGoogleDomains { get; init; } = [];

    /// <summary>Allowed Microsoft Entra tenant IDs (`tid` claim).</summary>
    public IReadOnlyList<string> AllowedEntraTenants { get; init; } = [];

    /// <summary>Whether consumer Gmail accounts are permitted when no Workspace domain matches.</summary>
    public bool AllowConsumerGoogle { get; init; }

    /// <summary>Optional home node WebSocket URL for SaaS routing.</summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Domain record persists home node WebSocket URL string.")]
    public string? HomeWebSocketUrl { get; init; }

    /// <summary>Creation timestamp (UTC).</summary>
    public DateTimeOffset CreatedAt { get; init; }
}
