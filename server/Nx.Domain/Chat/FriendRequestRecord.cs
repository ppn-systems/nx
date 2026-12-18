// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat;

/// <summary>
/// Domain representation of a pending intra-organization friend request.
/// </summary>
public sealed record FriendRequestRecord
{
    /// <summary>Owning organization identifier.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Unique request identifier.</summary>
    public required FriendRequestId Id { get; init; }

    /// <summary>Sender member identifier.</summary>
    public required MemberId SenderId { get; init; }

    /// <summary>Recipient member identifier.</summary>
    public required MemberId RecipientId { get; init; }

    /// <summary>Counterpart member identifier relative to the viewer.</summary>
    public required MemberId PeerMemberId { get; init; }

    /// <summary>Counterpart display name.</summary>
    public required string PeerDisplayName { get; init; }

    /// <summary>Counterpart email address.</summary>
    public required string PeerEmail { get; init; }

    /// <summary>Counterpart S3 avatar object identifier, if set.</summary>
    public StorageObjectId? PeerAvatarObjectId { get; init; }

    /// <summary>Optional greeting text.</summary>
    public string Greeting { get; init; } = string.Empty;

    /// <summary>Origin source label.</summary>
    public string Source { get; init; } = string.Empty;

    /// <summary>Request lifecycle status.</summary>
    public FriendRequestStatus Status { get; init; } = FriendRequestStatus.Pending;

    /// <summary>UTC creation timestamp.</summary>
    public DateTimeOffset CreatedAt { get; init; }
}
