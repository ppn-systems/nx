// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat.Rooms;

/// <summary>
/// Domain representation of a persisted chat room.
/// </summary>
public sealed record RoomRecord
{
    /// <summary>Owning organization identifier.</summary>
    public required OrganizationId OrganizationId { get; init; }

    /// <summary>Room identifier.</summary>
    public required RoomId Id { get; init; }

    /// <summary>Room kind.</summary>
    public required RoomKind Kind { get; init; }

    /// <summary>Channel name, or <see langword="null"/> for direct rooms.</summary>
    public string? Name { get; init; }

    /// <summary>Optional channel topic.</summary>
    public string? Topic { get; init; }

    /// <summary>Monotonic head sequence number for the room timeline.</summary>
    public long LastSeq { get; init; }

    /// <summary>Metadata version counter.</summary>
    public int MetadataVersion { get; init; }

    /// <summary>Current room member count.</summary>
    public int MemberCount { get; init; }

    /// <summary>Posting policy.</summary>
    public RoomPostPolicy PostPolicy { get; init; }

    /// <summary>Directory sync source for managed channels, or <see langword="null"/>.</summary>
    public string? ManagedSource { get; init; }

    /// <summary>Creator member identifier.</summary>
    public required MemberId CreatedBy { get; init; }

    /// <summary>UTC creation timestamp.</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>UTC archival timestamp, or <see langword="null"/> when active.</summary>
    public DateTimeOffset? ArchivedAt { get; init; }

    /// <summary>
    /// When an administrator closed the room, or <see langword="null"/> when open. A closed room keeps its members and
    /// messages and takes no new content; unlike <see cref="ArchivedAt"/> it stays in every member's room list.
    /// </summary>
    public DateTimeOffset? ClosedAt { get; init; }

    /// <summary>S3-backed group/channel avatar object identifier.</summary>
    public StorageObjectId? AvatarObjectId { get; init; }

    /// <summary>Configurable member permission flags.</summary>
    public RoomMemberPermissions MemberPermissions { get; init; } = RoomMemberPermissions.All;

    /// <summary>Whether messages from room owner/moderators are highlighted.</summary>
    public bool HighlightAdminMessages { get; init; } = true;

    /// <summary>Whether newly joined members can view prior room history.</summary>
    public bool AllowNewMemberHistory { get; init; } = true;

    /// <summary>Disappearing message lifetime in seconds (<c>0</c> = disabled).</summary>
    public int DisappearingSeconds { get; init; }

    /// <summary>Whether the room's "block sharing" deterrence flag is on.</summary>
    public bool IsSharingBlocked { get; init; }
}
