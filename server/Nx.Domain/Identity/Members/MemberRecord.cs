// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity.Members;

/// <summary>
/// Organization-scoped member account record.
/// </summary>
public sealed record MemberRecord
{
    /// <summary>Owning organization identifier.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Member identifier.</summary>
    public required MemberId Id { get; init; }

    /// <summary>Display name shown in chat.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Normalized email address.</summary>
    public string? EmailNormalized { get; init; }

    /// <summary>Nalix Base64-encoded PBKDF2 password hash, or <see langword="null"/> when unset.</summary>
    public string? PasswordHash { get; init; }

    /// <summary>True when the member must rotate their temporary password on next sign-in.</summary>
    public bool MustChangePassword { get; init; }

    /// <summary>Monotonic RBAC permission epoch bumped when this member's roles change.</summary>
    public int PermissionEpoch { get; init; } = 1;

    /// <summary>Coarse organization role.</summary>
    public required OrganizationRole Role { get; init; }

    /// <summary>Capability add-ons granted to this member.</summary>
    public OrganizationCapabilities Capabilities { get; init; }

    /// <summary>Provisioning lifecycle status.</summary>
    public required MemberStatus Status { get; init; }

    /// <summary>Coarse last-seen timestamp (UTC).</summary>
    public DateTimeOffset? LastSeenAt { get; init; }

    /// <summary>Creation timestamp (UTC).</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>S3-backed avatar object identifier.</summary>
    public StorageObjectId? AvatarObjectId { get; init; }

    /// <summary>S3-backed cover image object identifier.</summary>
    public StorageObjectId? CoverObjectId { get; init; }

    /// <summary>Optional business description or bio.</summary>
    public string BioDescription { get; init; } = string.Empty;

    /// <summary>Optional self-reported gender.</summary>
    public MemberGender Gender { get; init; }

    /// <summary>Optional day of birth (<c>1..31</c>) or <c>0</c>.</summary>
    public byte BirthDay { get; init; }

    /// <summary>Optional month of birth (<c>1..12</c>) or <c>0</c>.</summary>
    public byte BirthMonth { get; init; }

    /// <summary>Optional year of birth or <c>0</c>.</summary>
    public short BirthYear { get; init; }

    /// <summary>Optional phone number.</summary>
    public string PhoneNumber { get; init; } = string.Empty;
}
