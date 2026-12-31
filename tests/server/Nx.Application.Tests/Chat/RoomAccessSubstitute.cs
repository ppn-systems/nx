// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Contracts.Identity.Members;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Server.TestDoubles.Identity;

namespace Nx.Application.Tests.Chat;

/// <summary>Creates an <see cref="IRoomAccessStore"/> substitute for the room-access guard.</summary>
internal static class RoomAccessSubstitute
{
    /// <summary>
    /// Answers the guard's read from <paramref name="identity"/> and from
    /// the substitute's <see cref="IRoomAccessStore.GetRoomWithMembershipAsync"/>, which each test configures and counts.
    /// </summary>
    internal static IRoomAccessStore Create(InMemoryIdentityStore identity)
    {
        IRoomAccessStore store = Substitute.For<IRoomAccessStore>();
        _ = store
            .GetRoomActorAsync(Arg.Any<OrganizationId>(), Arg.Any<RoomId>(), Arg.Any<MemberId>(), Arg.Any<CancellationToken>())
            .Returns(call => ReadAsync(store, identity, call.Arg<OrganizationId>(), call.Arg<RoomId>(), call.Arg<MemberId>()));
        return store;
    }

    private static async Task<RoomActorRead> ReadAsync(
        IRoomAccessStore store,
        InMemoryIdentityStore identity,
        OrganizationId organizationId,
        RoomId roomId,
        MemberId memberId)
    {
        MemberRecord? caller = await identity.GetMemberAsync(organizationId, memberId).ConfigureAwait(false);
        if (caller is null || caller.Status != MemberStatus.Active)
        {
            return new RoomActorRead(caller?.Status, caller?.DisplayName ?? string.Empty, null, false);
        }

        RoomWithMembership? room = await store.GetRoomWithMembershipAsync(organizationId, roomId, memberId).ConfigureAwait(false);
        OrganizationRecord? organization = await identity.GetOrganizationAsync(organizationId).ConfigureAwait(false);
        return new RoomActorRead(caller.Status, caller.DisplayName, room, organization is { ChatReceiptsEnabled: true });
    }
}
