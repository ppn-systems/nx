// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat;

/// <summary>One member's read position in a room.</summary>
/// <param name="MemberId">The member.</param>
/// <param name="LastReadSeq">The highest room sequence the member has read.</param>
public readonly record struct RoomReadCursor(MemberId MemberId, long LastReadSeq);

/// <summary>
/// Segregated persistence port for organization-isolated internal chat rooms and memberships.
/// </summary>
public interface IRoomStore
{
    /// <summary>Gets a room strictly inside <paramref name="organizationId"/>.</summary>
    Task<RoomRecord?> GetRoomAsync(OrganizationId organizationId, RoomId roomId, CancellationToken ct = default);

    /// <summary>Gets a room membership record strictly inside <paramref name="organizationId"/>.</summary>
    Task<RoomMemberRecord?> GetRoomMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>
    /// Gets a room membership record like <see cref="GetRoomMemberAsync"/>, but null when the room is deleted (archived) as well.
    /// </summary>
    Task<RoomMemberRecord?> GetLiveRoomMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>
    /// <see cref="GetLiveRoomMemberAsync"/> for a read of a file of the room, in the same single read: <c>FileCleared</c> is true
    /// when messages hold <paramref name="objectId"/> and the member cleared every one of them. A file no message holds is not.
    /// </summary>
    Task<(RoomMemberRecord? Member, bool FileCleared)> GetLiveRoomMemberForFileAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        StorageObjectId objectId,
        CancellationToken ct = default);

    /// <summary>Lists all members of <paramref name="roomId"/> inside <paramref name="organizationId"/>.</summary>
    Task<IReadOnlyList<RoomMemberRecord>> ListRoomMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default);

    /// <summary>How far each member of <paramref name="roomId"/> has read, inside <paramref name="organizationId"/>.</summary>
    Task<IReadOnlyList<RoomReadCursor>> ListRoomReadCursorsAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default);

    /// <summary>
    /// Lists the room identifiers of <paramref name="memberId"/> inside <paramref name="organizationId"/> only when that member is
    /// active; empty otherwise.
    /// </summary>
    Task<IReadOnlyList<RoomId>> ListActiveMemberRoomIdsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>
    /// Opens the existing 1-1 direct room for <c>(directLow, directHigh)</c> or atomically creates it with both memberships.
    /// </summary>
    Task<(RoomRecord Room, bool Created)> OpenOrCreateDirectRoomAsync(
        OrganizationId organizationId,
        RoomId candidateRoomId,
        MemberId callerId,
        MemberId directLow,
        MemberId directHigh,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Creates a public or private channel and its initial memberships atomically.</summary>
    Task<RoomRecord> CreateChannelAsync(
        OrganizationId organizationId,
        RoomRecord room,
        IReadOnlyList<RoomMemberRecord> initialMembers,
        CancellationToken ct = default);

    /// <summary>
    /// Lists the open public channels of <paramref name="organizationId"/> whose name holds <paramref name="nameQuery"/>,
    /// ignoring accents, ordered by folded name then id.
    /// </summary>
    /// <remarks>A cursor that is not a public channel of the organization gives an empty page.</remarks>
    Task<IReadOnlyList<PublicChannelRecord>> ListPublicChannelsAsync(
        OrganizationId organizationId,
        MemberId callerId,
        string nameQuery,
        RoomId afterRoomId,
        int limit,
        CancellationToken ct = default);

    /// <summary>Adds <paramref name="memberId"/> to a public channel if not already a member.</summary>
    /// <remarks>Joining settles the member's pending invitation to the room as accepted, in the same transaction; its id is returned, else empty.</remarks>
    Task<(bool Joined, int MetadataVersion, RoomInvitationId SettledInvitationId)> JoinPublicChannelAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Adds any non-member entries from <paramref name="memberIds"/> to <paramref name="roomId"/> and returns the newly added IDs.</summary>
    /// <remarks>Being added settles a member's pending invitation to the room as accepted, in the same transaction.</remarks>
    Task<(IReadOnlyList<MemberId> Added, IReadOnlyList<ClosedRoomInvitation> Settled)> AddRoomMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        IReadOnlyList<MemberId> memberIds,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Removes <paramref name="memberId"/> from <paramref name="roomId"/> and decrements <c>member_count</c>.</summary>
    /// <remarks>Removing cancels the member's pending invitation to the room in the same transaction; its id is returned, else empty.</remarks>
    Task<(bool Removed, RoomInvitationId CancelledInvitationId)> LeaveRoomAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default);
}
