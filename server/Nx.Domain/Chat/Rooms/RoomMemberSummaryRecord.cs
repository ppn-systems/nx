// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat.Rooms;

/// <summary>
/// Domain projection of a room member with display metadata.
/// </summary>
public sealed record RoomMemberSummaryRecord
{
    /// <summary>Member identifier.</summary>
    public required MemberId MemberId { get; init; }

    /// <summary>Member display name.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Member role inside the room.</summary>
    public RoomMemberRole Role { get; init; } = RoomMemberRole.Member;

    /// <summary>Optional S3-backed avatar object identifier.</summary>
    public StorageObjectId? AvatarObjectId { get; init; }

    /// <summary>UTC timestamp when the member joined.</summary>
    public DateTimeOffset JoinedAt { get; init; }
}
