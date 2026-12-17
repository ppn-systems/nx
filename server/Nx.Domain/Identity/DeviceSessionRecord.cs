// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity;

/// <summary>
/// Organization-scoped per-device session with token rotation overlap and retired token reuse tracking.
/// </summary>
public sealed record DeviceSessionRecord
{
    /// <summary>Owning organization identifier.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Device session identifier.</summary>
    public required DeviceSessionId Id { get; init; }

    /// <summary>Owning member identifier.</summary>
    public required MemberId MemberId { get; init; }

    /// <summary>Client-generated device identifier.</summary>
    public required Guid DeviceId { get; init; }

    /// <summary>Human-readable device label.</summary>
    public string DeviceName { get; init; } = string.Empty;

    /// <summary>SHA-256 hash of the active <c>nxs_</c> token.</summary>
    public required byte[] TokenHash { get; init; }

    /// <summary>SHA-256 hash of the immediately preceding rotated token, if within overlap.</summary>
    public byte[]? PrevTokenHash { get; init; }

    /// <summary>Overlap expiration timestamp (UTC) for <see cref="PrevTokenHash"/>.</summary>
    public DateTimeOffset? PrevValidUntil { get; init; }

    /// <summary>Most recently retired token hash retained for theft/reuse detection.</summary>
    public byte[]? RetiredHash1 { get; init; }

    /// <summary>Second most recently retired token hash retained for theft/reuse detection.</summary>
    public byte[]? RetiredHash2 { get; init; }

    /// <summary>Third most recently retired token hash retained for theft/reuse detection.</summary>
    public byte[]? RetiredHash3 { get; init; }

    /// <summary>Session creation timestamp (UTC).</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>Last authentication or activity timestamp (UTC).</summary>
    public DateTimeOffset LastSeenAt { get; init; }

    /// <summary>Sliding idle expiration timestamp (UTC).</summary>
    public DateTimeOffset IdleExpiresAt { get; init; }

    /// <summary>Hard absolute expiration timestamp (UTC).</summary>
    public DateTimeOffset AbsoluteExpiresAt { get; init; }

    /// <summary>Revocation timestamp (UTC), or <see langword="null"/> if active.</summary>
    public DateTimeOffset? RevokedAt { get; init; }

    /// <summary>Revocation reason when <see cref="RevokedAt"/> is set.</summary>
    public SessionRevokeReason? RevokeReason { get; init; }

    /// <summary>Monotonic revocation epoch checked on reconnect/resume.</summary>
    public int RevocationEpoch { get; init; } = 1;
}
