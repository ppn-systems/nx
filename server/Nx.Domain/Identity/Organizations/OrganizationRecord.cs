// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Sessions;

namespace Nx.Domain.Identity.Organizations;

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

    /// <summary>Optional home node WebSocket URL for SaaS routing.</summary>
    [SuppressMessage("Design", "CA1056:URI-like properties should not be strings", Justification = "Domain record persists home node WebSocket URL string.")]
    public string? HomeWebSocketUrl { get; init; }

    /// <summary>Creation timestamp (UTC).</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// When <see langword="false"/>, members do not see each other's typing or read positions
    /// (no typing or receipt pushes, empty read-state replies). The member's own read cursor still advances.
    /// </summary>
    public bool ChatReceiptsEnabled { get; init; } = true;

    /// <summary>The organization's sign-in rules.</summary>
    public SignInRules SignInRules { get; init; } = SignInRules.Default;

    /// <summary>Counts the changes of <see cref="SignInRules"/>, so a save from an older view is refused.</summary>
    public int SignInRulesVersion { get; init; }

    /// <summary>Storage object of the organization logo, or <see langword="null"/> when there is none.</summary>
    public StorageObjectId? LogoObjectId { get; init; }
}
