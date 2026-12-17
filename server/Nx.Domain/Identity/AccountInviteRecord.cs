// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Identity;

/// <summary>
/// Single-use organization admin invitation awaiting first IdP sign-in binding.
/// </summary>
public sealed record AccountInviteRecord
{
    /// <summary>Owning organization identifier.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Invitation identifier.</summary>
    public required InviteId Id { get; init; }

    /// <summary>Pre-created member identifier.</summary>
    public required MemberId MemberId { get; init; }

    /// <summary>Normalized invited email address.</summary>
    public required string EmailNormalized { get; init; }

    /// <summary>SHA-256 hash of the invite link token.</summary>
    public required byte[] TokenHash { get; init; }

    /// <summary>Invitation expiration timestamp (UTC).</summary>
    public required DateTimeOffset ExpiresAt { get; init; }

    /// <summary>Timestamp when the invite was consumed, or <see langword="null"/> if pending.</summary>
    public DateTimeOffset? ConsumedAt { get; init; }

    /// <summary>Admin member identifier that issued the invite.</summary>
    public required MemberId CreatedBy { get; init; }

    /// <summary>Creation timestamp (UTC).</summary>
    public DateTimeOffset CreatedAt { get; init; }
}
