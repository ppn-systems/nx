// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;

namespace Nx.Application.Tests;

/// <summary>Creates an <see cref="IRoomAccessStore"/> substitute for the room-access guard.</summary>
internal static class RoomAccessSubstitute
{
    /// <summary>
    /// NSubstitute replaces default interface methods too, so the guard's read is answered here from the directory and from
    /// the substitute's <see cref="IRoomAccessStore.GetRoomWithMembershipAsync"/>, which each test configures and counts.
    /// </summary>
    internal static IRoomAccessStore Create()
    {
        IRoomAccessStore store = Substitute.For<IRoomAccessStore>();
        _ = store
            .GetRoomActorAsync(Arg.Any<IMemberDirectoryReader>(), Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>())
            .Returns(call => ReadAsync(store, call.Arg<IMemberDirectoryReader>(), call.Arg<OrganizationId>(), call.Arg<RoomId>(), call.Arg<MemberId>()));
        return store;
    }

    private static async Task<RoomActorRead> ReadAsync(
        IRoomAccessStore store,
        IMemberDirectoryReader directory,
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId)
    {
        MemberRecord? caller = await directory.GetMemberAsync(organizationId, memberId).ConfigureAwait(false);
        if (caller is null || caller.Status != MemberStatus.Active)
        {
            return new RoomActorRead(caller?.Status, caller?.DisplayName ?? string.Empty, null, null);
        }

        RoomWithMembership? room = await store.GetRoomWithMembershipAsync(organizationId, roomId, memberId).ConfigureAwait(false);
        return new RoomActorRead(caller.Status, caller.DisplayName, room, null);
    }
}
