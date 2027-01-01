// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Rooms;

/// <summary>
/// Persistence port of channel administration. Every write runs in one transaction under the room row lock: it asks
/// <see cref="RoomAdministrationPolicy"/>, applies the change, adds the system message the room sees and the audit row.
/// </summary>
public interface IRoomAdministrationStore
{
    /// <summary>
    /// Returns up to <c>query.Limit + 1</c> public and private channels: by cursor ordered by folded name, by number in the
    /// order asked and with how many match.
    /// </summary>
    Task<AdministeredRoomPage> ListRoomsAsync(
        OrganizationId organizationId,
        AdministeredRoomQuery query,
        CancellationToken ct = default);

    /// <summary>
    /// Returns up to <c>limit + 1</c> members of a channel whose folded display name holds <c>nameQuery</c> (empty:
    /// all), ordered by role from owner down, then folded name, then id. The page after <c>afterMemberId</c> starts at
    /// that person's name and <c>afterRole</c>, whether or not they are still in the room. Reading the members of a
    /// private channel writes an audit row in the same transaction; the search text is not part of it. With an
    /// <c>offset</c> the page is the one behind that many members, and the total tells how many match.
    /// </summary>
    Task<(OpStatus Status, IReadOnlyList<RoomMemberSummaryRecord> Members, PageTotal Total)> ListMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        string nameQuery,
        MemberId afterMemberId,
        RoomMemberRole afterRole,
        int limit,
        DateTimeOffset nowUtc,
        int? offset = null,
        CancellationToken ct = default);

    /// <summary>Appoints a member as owner or makes them a plain member.</summary>
    Task<AdministeredRoomChange> SetRoleAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        MemberId targetId,
        RoomMemberRole role,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Adds the members who are not yet in the channel.</summary>
    Task<AdministeredRoomChange> AddMembersAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        IReadOnlyList<MemberId> memberIds,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Removes a member.</summary>
    Task<AdministeredRoomChange> RemoveMemberAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        MemberId targetId,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);

    /// <summary>Closes or reopens a channel.</summary>
    Task<AdministeredRoomChange> SetClosedAsync(
        OrganizationId organizationId,
        RoomId roomId,
        MemberId actorId,
        bool isClosed,
        DateTimeOffset nowUtc,
        CancellationToken ct = default);
}
