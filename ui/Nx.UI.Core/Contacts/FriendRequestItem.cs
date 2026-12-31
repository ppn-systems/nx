// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.Core.Contacts;

/// <summary>
/// Pending incoming or outgoing intra-organization friend request.
/// </summary>
public sealed record FriendRequestItem
{
    /// <summary>Unique request identifier.</summary>
    public required Guid RequestId { get; init; }

    /// <summary>Counterpart member identifier.</summary>
    public required Guid PeerMemberId { get; init; }

    /// <summary>Counterpart display name.</summary>
    public required string PeerDisplayName { get; init; }

    /// <summary>Counterpart organization email.</summary>
    public string PeerEmail { get; init; } = string.Empty;

    /// <summary>Counterpart S3 avatar object identifier.</summary>
    public Guid PeerAvatarObjectId { get; init; }

    /// <summary>Optional greeting message.</summary>
    public string Greeting { get; init; } = string.Empty;

    /// <summary>Origin source identifier.</summary>
    public string Source { get; init; } = string.Empty;

    /// <summary>Deterministic avatar palette index (<c>0..5</c>).</summary>
    public int AvatarColorIndex { get; init; }

    /// <summary>UTC creation timestamp.</summary>
    public DateTimeOffset CreatedAtUtc { get; init; }
}
