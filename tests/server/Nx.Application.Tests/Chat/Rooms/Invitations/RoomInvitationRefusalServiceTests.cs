// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Chat.Rooms;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat.Rooms;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Roles;
using Xunit;

namespace Nx.Application.Tests.Chat.Rooms.Invitations;

/// <summary>A refusal of the store, when the room changed after the service's checks, answers like those checks.</summary>
public sealed class RoomInvitationRefusalServiceTests
{
    [Theory]
    [InlineData(RoomInvitationCreateStatus.AlreadyInvited, OpStatus.Conflict)]
    [InlineData(RoomInvitationCreateStatus.AlreadyMember, OpStatus.Conflict)]
    [InlineData(RoomInvitationCreateStatus.RoomArchived, OpStatus.Forbidden)]
    [InlineData(RoomInvitationCreateStatus.RoomNotFound, OpStatus.NotFound)]
    public async Task NothingWritten_ReturnsTheStatus_AndNotifiesNobody(RoomInvitationCreateStatus refusal, OpStatus expected)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId owner = MemberId.NewVersion7();
        MemberId invitee = MemberId.NewVersion7();
        RoomId room = RoomId.NewVersion7();
        IMemberDirectoryReader directory = Substitute.For<IMemberDirectoryReader>();
        _ = directory.GetMemberAsync(organization, invitee, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<MemberRecord?>(new MemberRecord
            {
                OrganizationId = organization,
                Id = invitee,
                DisplayName = "Invitee",
                Status = MemberStatus.Active,
                Role = OrganizationRole.Member,
            }));
        IRoomAccessStore access = Substitute.For<IRoomAccessStore>();
        _ = access.GetRoomActorAsync(organization, room, owner, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new RoomActorRead(
                MemberStatus.Active,
                "Owner",
                new RoomWithMembership(
                    new RoomRecord { OrganizationId = organization, Id = room, Kind = RoomKind.PrivateChannel, CreatedBy = owner },
                    new RoomMemberRecord { OrganizationId = organization, RoomId = room, MemberId = owner, Role = RoomMemberRole.Owner }),
                ChatReceiptsEnabled: true)));
        IRoomInvitationStore store = Substitute.For<IRoomInvitationStore>();
        _ = store.CreateRoomInvitationAsync(organization, Arg.Any<RoomInvitationId>(), room, owner, invitee, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((refusal, RoomInvitationId.Empty)));
        IChatRealtimeNotifier notifier = Substitute.For<IChatRealtimeNotifier>();
        RoomInvitationService service = new(
            store, Substitute.For<IRoomStore>(), access, directory, Substitute.For<IConnectionGroupMembership>(), notifier, TimeProvider.System);
        RequestContext context = new()
        {
            OrganizationId = organization,
            MemberId = owner,
            Permissions = EffectivePermissionSet.FromDefinitions(SystemRoleCatalog.CreateSystemRoles(organization, DateTimeOffset.UtcNow)),
        };

        Assert.Equal(expected, await service.SendRoomInvitationAsync(context, room, invitee).ConfigureAwait(true));

        Assert.Empty(notifier.ReceivedCalls());
    }
}
