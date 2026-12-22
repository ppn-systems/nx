// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Abstractions.Persistence.Chat;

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

    /// <summary>Lists all members of <paramref name="roomId"/> inside <paramref name="organizationId"/>.</summary>
    Task<IReadOnlyList<RoomMemberRecord>> ListRoomMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        CancellationToken ct = default);

    /// <summary>Lists all room identifiers that <paramref name="memberId"/> belongs to inside <paramref name="organizationId"/>.</summary>
    Task<IReadOnlyList<RoomId>> ListMemberRoomIdsAsync(
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default);

    /// <summary>
    /// Lists the room identifiers of <paramref name="memberId"/> only when that member is active; empty otherwise.
    /// A store that holds members and rooms in one database answers in one statement and does not use
    /// <paramref name="memberDirectory"/>; this default checks the directory first.
    /// </summary>
    async Task<IReadOnlyList<RoomId>> ListActiveMemberRoomIdsAsync(
        IMemberDirectoryReader memberDirectory,
        OrganizationId organizationId,
        MemberId memberId,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memberDirectory);

        MemberRecord? member = await memberDirectory.GetMemberAsync(organizationId, memberId, ct).ConfigureAwait(false);
        return member is null || member.Status != MemberStatus.Active
            ? []
            : await this.ListMemberRoomIdsAsync(organizationId, memberId, ct).ConfigureAwait(false);
    }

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

    /// <summary>Adds <paramref name="memberId"/> to a public channel if not already a member.</summary>
    Task<(bool Joined, int MetadataVersion)> JoinPublicChannelAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Adds any non-member entries from <paramref name="memberIds"/> to <paramref name="roomId"/> and returns the newly added IDs.</summary>
    Task<IReadOnlyList<MemberId>> AddRoomMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        IReadOnlyList<MemberId> memberIds,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Removes <paramref name="memberId"/> from <paramref name="roomId"/> and decrements <c>member_count</c>.</summary>
    Task<bool> LeaveRoomAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId,
        CancellationToken ct = default);
}
