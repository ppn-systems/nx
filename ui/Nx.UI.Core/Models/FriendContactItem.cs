// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Models;

/// <summary>
/// Accepted intra-organization friend contact entry.
/// </summary>
public sealed record FriendContactItem
{
    /// <summary>Friend member identifier.</summary>
    public required Guid MemberId { get; init; }

    /// <summary>Display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Organization email.</summary>
    public string Email { get; init; } = string.Empty;

    /// <summary>S3 avatar object identifier.</summary>
    public Guid AvatarObjectId { get; init; }

    /// <summary>Cached avatar image bytes, if available.</summary>
    public byte[]? AvatarBytes { get; init; }

    /// <summary>Deterministic avatar palette index (<c>0..5</c>).</summary>
    public int AvatarColorIndex { get; init; }

    /// <summary>UTC timestamp when the friendship was established.</summary>
    public DateTimeOffset FriendedAtUtc { get; init; }
}
