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
    /// <summary>Overlap window allowing the immediately preceding token hash during concurrent rotation.</summary>
    public static readonly TimeSpan RotationOverlapWindow = TimeSpan.FromSeconds(60);

    /// <summary>Sliding idle expiration duration.</summary>
    public static readonly TimeSpan IdleLifetime = TimeSpan.FromDays(30);

    /// <summary>Hard absolute expiration duration.</summary>
    public static readonly TimeSpan AbsoluteLifetime = TimeSpan.FromDays(90);

    /// <summary>Default human-readable device name when none is provided.</summary>
    public const string DefaultDeviceName = "Nx Client";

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

    /// <summary>Creates a new active <see cref="DeviceSessionRecord"/> with initial idle and absolute lifetimes.</summary>
    public static DeviceSessionRecord CreateNew(
        OrganizationId organizationId,
        MemberId memberId,
        Guid deviceId,
        string? deviceName,
        byte[] tokenHash,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(tokenHash);

        return new DeviceSessionRecord
        {
            OrganizationId = organizationId,
            Id = DeviceSessionId.NewVersion7(),
            MemberId = memberId,
            DeviceId = deviceId,
            DeviceName = string.IsNullOrWhiteSpace(deviceName) ? DefaultDeviceName : deviceName.Trim(),
            TokenHash = tokenHash,
            CreatedAt = nowUtc,
            LastSeenAt = nowUtc,
            IdleExpiresAt = nowUtc + IdleLifetime,
            AbsoluteExpiresAt = nowUtc + AbsoluteLifetime,
            RevocationEpoch = 1,
        };
    }

    /// <summary>Returns <see langword="true"/> if this session is revoked or past idle/absolute expiration at <paramref name="nowUtc"/>.</summary>
    public bool IsExpiredAt(DateTimeOffset nowUtc)
        => this.RevokedAt is not null || this.AbsoluteExpiresAt <= nowUtc || this.IdleExpiresAt <= nowUtc;

    /// <summary>Computes the next sliding idle expiration timestamp clamped to <see cref="AbsoluteExpiresAt"/>.</summary>
    public DateTimeOffset ComputeClampedIdleExpiry(DateTimeOffset nowUtc)
    {
        DateTimeOffset candidate = nowUtc + IdleLifetime;
        return candidate > this.AbsoluteExpiresAt ? this.AbsoluteExpiresAt : candidate;
    }

    /// <summary>
    /// Returns a rotated <see cref="DeviceSessionRecord"/> with <paramref name="newTokenHash"/> active
    /// and the prior hashes shifted through the 3-slot retired ring buffer.
    /// </summary>
    public DeviceSessionRecord RotateToken(byte[] newTokenHash, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(newTokenHash);

        return this with
        {
            RetiredHash3 = this.RetiredHash2,
            RetiredHash2 = this.RetiredHash1,
            RetiredHash1 = this.PrevTokenHash,
            PrevTokenHash = this.TokenHash,
            PrevValidUntil = nowUtc + RotationOverlapWindow,
            TokenHash = newTokenHash,
            LastSeenAt = nowUtc,
            IdleExpiresAt = this.ComputeClampedIdleExpiry(nowUtc),
        };
    }
}
