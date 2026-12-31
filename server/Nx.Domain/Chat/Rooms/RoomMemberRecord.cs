// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat.Rooms;

/// <summary>
/// Domain representation of a member's participation and read state in a room.
/// </summary>
public sealed record RoomMemberRecord
{
    /// <summary>Owning organization identifier.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Room identifier.</summary>
    public required RoomId RoomId { get; init; }

    /// <summary>Member identifier.</summary>
    public required MemberId MemberId { get; init; }

    /// <summary>Role inside the room.</summary>
    public RoomMemberRole Role { get; init; } = RoomMemberRole.Member;

    /// <summary>UTC timestamp when the member joined.</summary>
    public DateTimeOffset JoinedAt { get; init; }

    /// <summary>Room sequence when the member joined.</summary>
    public long JoinedSeq { get; init; }

    /// <summary>Highest room sequence acknowledged as read by this member.</summary>
    public long LastReadSeq { get; init; }

    /// <summary>Direct <c>@user</c> mention count since <see cref="LastReadSeq"/>.</summary>
    public int MentionCount { get; init; }

    /// <summary>Notification preference.</summary>
    public NotifyLevel NotifyLevel { get; init; } = NotifyLevel.Default;

    /// <summary>Optional UTC timestamp until which notifications are muted.</summary>
    public DateTimeOffset? MutedUntil { get; init; }

    /// <summary>Whether the member pinned this conversation to the top of their sidebar.</summary>
    public bool IsPinned { get; init; }

    /// <summary>Optional UTC timestamp when pinned.</summary>
    public DateTimeOffset? PinnedAt { get; init; }

    /// <summary>Whether the member hid this conversation.</summary>
    public bool IsHidden { get; init; }

    /// <summary>Sequence number up to which the member cleared their own visible history.</summary>
    public long ClearedBeforeSeq { get; init; }
}
