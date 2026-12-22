// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Persistence.Chat;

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
    /// Reads the caller, the room and the caller's membership strictly inside <paramref name="organizationId"/>.
    /// A store that holds members and rooms in one database answers in one statement and does not use
    /// <paramref name="memberDirectory"/>; this default reads the caller from the directory and then, only for an active caller,
    /// the room. <see cref="RoomActorRead.Room"/> is meaningful only when the caller is active.
    /// </summary>
    async Task<RoomActorRead> GetRoomActorAsync(
        IMemberDirectoryReader memberDirectory,
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        System.ArgumentNullException.ThrowIfNull(memberDirectory);

        MemberRecord? caller = await memberDirectory.GetMemberAsync(organizationId, memberId, ct).ConfigureAwait(false);
        if (caller is null || caller.Status != MemberStatus.Active)
        {
            return new RoomActorRead(caller?.Status, caller?.DisplayName ?? string.Empty, null, null);
        }

        RoomWithMembership? room = await this.GetRoomWithMembershipAsync(organizationId, roomId, memberId, ct).ConfigureAwait(false);
        return new RoomActorRead(caller.Status, caller.DisplayName, room, null);
    }
}
