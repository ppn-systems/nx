// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Nx.Abstractions.Context;
using Nx.Abstractions.Realtime;
using Nx.Application.Chat;
using Nx.Application.Identity;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

/// <summary>The invitee's open invitation list is told about an invitation a membership change closed, and only then.</summary>
public sealed class RoomInvitationClosedPushServiceTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000d001"));
    private static readonly MemberId s_owner = new(Guid.Parse("01930000-0000-7000-8000-00000000d101"));
    private static readonly MemberId s_member = new(Guid.Parse("01930000-0000-7000-8000-00000000d102"));
    private static readonly RoomId s_room = new(Guid.Parse("01930000-0000-7000-8000-00000000d201"));

    private readonly OrganizationUnitHarness _h = new();
    private readonly IChatRealtimeNotifier _notifier = Substitute.For<IChatRealtimeNotifier>();
    private readonly IRealtimeGroupManager _groups = Substitute.For<IRealtimeGroupManager>();

    public RoomInvitationClosedPushServiceTests()
    {
        _h.SeedMember(s_organization, s_owner, "owner", OrganizationRole.Owner);
        _h.SeedMember(s_organization, s_member, "member", OrganizationRole.Member);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Add_PushesTheSettledInvitationOnlyWhenThereWasOne(bool invited)
    {
        this.SeedRoom(RoomKind.PrivateChannel, withMember: false);
        RoomInvitationId invitation = invited ? await this.InviteAsync(s_room).ConfigureAwait(true) : RoomInvitationId.Empty;

        Assert.Equal(OpStatus.Ok, await this.Membership().AddRoomMembersAsync(Context(s_owner), s_room, [s_member]).ConfigureAwait(true));

        this.AssertPushed(invitation);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Join_PushesTheSettledInvitationOnlyWhenThereWasOne(bool invited)
    {
        this.SeedRoom(RoomKind.PublicChannel, withMember: false);
        RoomInvitationId invitation = invited ? await this.InviteAsync(s_room).ConfigureAwait(true) : RoomInvitationId.Empty;

        Assert.Equal(OpStatus.Ok, await this.Membership().JoinPublicChannelAsync(Context(s_member), s_room).ConfigureAwait(true));

        this.AssertPushed(invitation);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task RemoveAndLeave_PushTheCancelledInvitationOnlyWhenThereWasOne(bool invited, bool left)
    {
        this.SeedRoom(RoomKind.PrivateChannel, withMember: true);
        RoomInvitationId invitation = invited ? await this.InviteAsync(s_room).ConfigureAwait(true) : RoomInvitationId.Empty;

        OpStatus status = left
            ? await this.Membership().LeaveRoomAsync(Context(s_member), s_room).ConfigureAwait(true)
            : await new RoomModerationService(_h.Chat, _h.Chat, _h.Chat, _groups, _notifier, _h.Time, new InMemoryStorageObjectStore())
                .RemoveRoomMemberAsync(Context(s_owner), s_room, s_member).ConfigureAwait(true);

        Assert.Equal(OpStatus.Ok, status);
        this.AssertPushed(invitation);
        Assert.Empty(await _h.Chat.ListPendingRoomInvitationsAsync(s_organization, s_member).ConfigureAwait(true));
    }

    [Fact]
    public async Task UnitMembershipChange_PushesEachClosedInvitation()
    {
        OrganizationUnitService service = new(_h.Units, _notifier, _groups, _h.Time, NullLogger.Instance, _h.Chat);
        RequestContext admin = Context(s_owner);
        (OpStatus created, Guid unitId, RoomId room) = await service.UpsertUnitAsync(admin, Guid.Empty, OrganizationUnitKind.Class, "A1").ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, created);

        RoomInvitationId settled = await this.InviteAsync(room).ConfigureAwait(true);
        _ = await service.SetUnitMembersAsync(admin, unitId, [s_member]).ConfigureAwait(true);
        this.AssertPushed(settled);

        _notifier.ClearReceivedCalls();
        RoomInvitationId cancelled = await this.InviteAsync(room).ConfigureAwait(true);
        _ = await service.SetUnitMembersAsync(admin, unitId, []).ConfigureAwait(true);
        this.AssertPushed(cancelled);
    }

    private static RequestContext Context(MemberId member)
        => new()
        {
            OrganizationId = s_organization,
            MemberId = member,
            Role = OrganizationRole.Owner,
            Permissions = EffectivePermissionSet.FromDefinitions(SystemRoleCatalog.CreateSystemRoles(s_organization, OrganizationUnitHarness.Start)),
            ConnectionKey = 1,
        };

    private RoomMembershipService Membership() => new(_h.Chat, _h.Chat, _h.Identity, _groups, _notifier, _h.Time);

    private void SeedRoom(RoomKind kind, bool withMember)
    {
        List<RoomMemberRecord> members = [new RoomMemberRecord { OrganizationId = s_organization, RoomId = s_room, MemberId = s_owner, Role = RoomMemberRole.Owner, JoinedAt = OrganizationUnitHarness.Start }];
        if (withMember)
        {
            members.Add(new RoomMemberRecord { OrganizationId = s_organization, RoomId = s_room, MemberId = s_member, Role = RoomMemberRole.Member, JoinedAt = OrganizationUnitHarness.Start });
        }

        _h.Chat.SeedRoom(
            new RoomRecord { OrganizationId = s_organization, Id = s_room, Kind = kind, Name = "r", MemberCount = members.Count, CreatedBy = s_owner, CreatedAt = OrganizationUnitHarness.Start },
            [.. members]);
    }

    private async Task<RoomInvitationId> InviteAsync(RoomId room)
    {
        (bool created, RoomInvitationId id) = await _h.Chat
            .CreateRoomInvitationAsync(s_organization, RoomInvitationId.NewVersion7(), room, s_owner, s_member, OrganizationUnitHarness.Start)
            .ConfigureAwait(false);
        Assert.True(created);
        return id;
    }

    private void AssertPushed(RoomInvitationId invitation)
    {
        object?[][] pushes =
        [
            .. _notifier.ReceivedCalls()
                .Where(static c => c.GetMethodInfo().Name == nameof(IChatRealtimeNotifier.PublishContactsChangedAsync))
                .Select(static c => c.GetArguments()[..4]),
        ];

        if (invitation.IsEmpty)
        {
            Assert.Empty(pushes);
            return;
        }

        Assert.Equal([s_organization, s_member, ContactsChangeKind.RoomInvitationUpdated, invitation.Value], Assert.Single(pushes));
    }
}
