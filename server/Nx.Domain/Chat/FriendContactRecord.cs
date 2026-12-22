// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat;

/// <summary>
/// Domain representation of an accepted intra-organization friend contact.
/// </summary>
public sealed record FriendContactRecord
{
    /// <summary>Owning organization identifier.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Friend's member identifier.</summary>
    public required MemberId MemberId { get; init; }

    /// <summary>Friend's display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Friend's organization email.</summary>
    public required string Email { get; init; }

    /// <summary>Friend's S3 avatar object identifier, if set.</summary>
    public StorageObjectId? AvatarObjectId { get; init; }

    /// <summary>UTC timestamp when the friendship was created.</summary>
    public DateTimeOffset FriendedAt { get; init; }
}
