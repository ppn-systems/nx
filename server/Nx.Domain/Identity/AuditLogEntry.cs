// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity;

/// <summary>
/// Append-only organization-scoped audit entry containing identifiers only (no PII or secrets).
/// </summary>
public sealed record AuditLogEntry
{
    /// <summary>Owning organization identifier.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Audit entry identifier (UUIDv7).</summary>
    public required Guid Id { get; init; }

    /// <summary>Acting member identifier, if applicable.</summary>
    public MemberId? ActorMemberId { get; init; }

    /// <summary>Target member identifier, if applicable.</summary>
    public MemberId? TargetMemberId { get; init; }

    /// <summary>Target device session identifier, if applicable.</summary>
    public DeviceSessionId? TargetSessionId { get; init; }

    /// <summary>Audit action kind.</summary>
    public required AuditActionKind Action { get; init; }

    /// <summary>Optional structured JSON detail containing non-sensitive identifiers/codes only.</summary>
    public string? DetailJson { get; init; }

    /// <summary>Audit event timestamp (UTC).</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Creates a new organization-scoped <see cref="AuditLogEntry"/>.</summary>
    public static AuditLogEntry Create(
        OrganizationId organizationId,
        MemberId? actorMemberId,
        AuditActionKind action,
        DateTimeOffset createdAt,
        MemberId? targetMemberId = null,
        DeviceSessionId? targetSessionId = null,
        string? detailJson = null)
        => new()
        {
            OrganizationId = organizationId,
            Id = Guid.CreateVersion7(),
            ActorMemberId = actorMemberId,
            TargetMemberId = targetMemberId,
            TargetSessionId = targetSessionId,
            Action = action,
            DetailJson = detailJson,
            CreatedAt = createdAt,
        };
}
