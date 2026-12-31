// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Rooms;

/// <summary>
/// Narrow persistence port for the shared caller room-access guard: reads a room and the caller's membership together.
/// </summary>
public interface IRoomAccessStore
{
    /// <summary>
    /// Gets a room and the membership of <paramref name="memberId"/> in one statement strictly inside <paramref name="organizationId"/>;
    /// null when the room does not exist in that organization, otherwise <see cref="RoomWithMembership.Membership"/> is null for a non-member.
    /// </summary>
    Task<RoomWithMembership?> GetRoomWithMembershipAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>
    /// Reads the caller, the room, the caller's membership and the organization's chat-receipt setting strictly inside
    /// <paramref name="organizationId"/>. <see cref="RoomActorRead.Room"/> and <see cref="RoomActorRead.ChatReceiptsEnabled"/>
    /// are meaningful only when the caller is active.
    /// </summary>
    Task<RoomActorRead> GetRoomActorAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>
    /// Whether the member cleared every message of the room that holds the file, alone or with everybody: the file is then gone
    /// for them. <see langword="false"/> for a file no message of the room holds.
    /// </summary>
    Task<bool> IsFileClearedForMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        StorageObjectId objectId,
        CancellationToken ct = default);
}
