// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Xunit;

namespace Nx.Application.Tests.Chat.Rooms;

/// <summary>Decision table of <see cref="RoomAuthorizer.CanManageRoomSettings"/> and its delegation to <see cref="RoomSettingsAccess"/>.</summary>
public sealed class RoomAuthorizerRoomSettingsAccessTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000a001"));
    private static readonly MemberId s_caller = new(Guid.Parse("01930000-0000-7000-8000-00000000a101"));
    private static readonly RoomId s_room = new(Guid.Parse("01930000-0000-7000-8000-00000000a201"));

    [Theory]
    [InlineData(RoomKind.PublicChannel)]
    [InlineData(RoomKind.PrivateChannel)]
    public void Channel_DecisionTable(RoomKind kind)
    {
        Check(OrganizationRole.Member, kind, RoomMemberRole.Moderator, true);
        Check(OrganizationRole.Admin, kind, null, true);
        Check(OrganizationRole.Owner, kind, null, true);
        Check(OrganizationRole.Member, kind, RoomMemberRole.Member, false);
        Check(OrganizationRole.Member, kind, null, false);
    }

    [Theory]
    [InlineData(OrganizationRole.Guest)]
    [InlineData(OrganizationRole.Member)]
    [InlineData(OrganizationRole.Admin)]
    [InlineData(OrganizationRole.Owner)]
    public void DirectRoom_MemberOfAnyOrganizationRole_IsTrue(OrganizationRole role)
        => Check(role, RoomKind.Direct, RoomMemberRole.Member, true);

    [Fact]
    public void DirectRoom_NonMemberAdmin_IsFalse()
        => Check(OrganizationRole.Admin, RoomKind.Direct, null, false);

    [Theory]
    [InlineData(RoomKind.PublicChannel)]
    [InlineData(RoomKind.PrivateChannel)]
    public void ClosedChannel_ChangesNoProfileOrSetting_AndIsNotDeleted_EvenByItsOwner(RoomKind kind)
    {
        RoomRecord room = new()
        {
            OrganizationId = s_organization,
            Id = s_room,
            Kind = kind,
            Name = "room",
            CreatedBy = s_caller,
            CreatedAt = DateTimeOffset.UnixEpoch,
            ClosedAt = DateTimeOffset.UnixEpoch,
        };
        RoomMemberRecord owner = new()
        {
            OrganizationId = s_organization,
            RoomId = s_room,
            MemberId = s_caller,
            Role = RoomMemberRole.Owner,
            JoinedAt = DateTimeOffset.UnixEpoch,
        };

        Assert.False(RoomAuthorizer.CanEditRoomProfile(OrganizationRole.Owner, room, owner));
        Assert.False(RoomAuthorizer.CanManageRoomSettings(OrganizationRole.Owner, room, owner));
        Assert.False(RoomAuthorizer.CanDeleteRoom(OrganizationRole.Owner, room, owner));
        RoomRecord open = room with { ClosedAt = null };
        Assert.True(RoomAuthorizer.CanEditRoomProfile(OrganizationRole.Owner, open, owner));
        Assert.True(RoomAuthorizer.CanDeleteRoom(OrganizationRole.Owner, open, owner));
    }

    private static void Check(OrganizationRole role, RoomKind kind, RoomMemberRole? membershipRole, bool expected)
    {
        RoomRecord room = new()
        {
            OrganizationId = s_organization,
            Id = s_room,
            Kind = kind,
            Name = "room",
            CreatedBy = s_caller,
            CreatedAt = DateTimeOffset.UnixEpoch,
        };
        RoomMemberRecord? membership = membershipRole is { } r
            ? new RoomMemberRecord
            {
                OrganizationId = s_organization,
                RoomId = s_room,
                MemberId = s_caller,
                Role = r,
                JoinedAt = DateTimeOffset.UnixEpoch,
            }
            : null;

        bool actual = RoomAuthorizer.CanManageRoomSettings(role, room, membership);

        Assert.Equal(expected, actual);
        Assert.Equal(
            actual,
            RoomSettingsAccess.CanManage(
                kind == RoomKind.Direct,
                membership is not null,
                membershipRole is RoomMemberRole.Moderator or RoomMemberRole.Owner,
                role is OrganizationRole.Admin or OrganizationRole.Owner));
    }
}
