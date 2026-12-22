// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Security;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Xunit;

namespace Nx.Application.Tests;

public sealed class RoomAuthorizerAddMembersAccessTests
{
    private static readonly OrganizationId s_organization = new(Guid.Parse("01930000-0000-7000-8000-00000000f001"));
    private static readonly MemberId s_caller = new(Guid.Parse("01930000-0000-7000-8000-00000000f101"));
    private static readonly RoomId s_room = new(Guid.Parse("01930000-0000-7000-8000-00000000f201"));

    [Theory]
    [InlineData(OrganizationRole.Member)]
    [InlineData(OrganizationRole.Admin)]
    public void PrivateChannel_CallerNotMember_ReturnsNotFound_ForMemberAndForOrganizationAdmin(OrganizationRole role)
        => Assert.Equal(OpStatus.NotFound, RoomAuthorizer.ResolveAddMembersAccess(Perms(true), role, Room(RoomKind.PrivateChannel), null));

    [Fact]
    public void PrivateChannel_ArchivedAndCallerNotMember_ReturnsNotFound()
        => Assert.Equal(
            OpStatus.NotFound,
            RoomAuthorizer.ResolveAddMembersAccess(Perms(true), OrganizationRole.Admin, Room(RoomKind.PrivateChannel, archived: true), null));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectRoom_ReturnsInvalid_WithAndWithoutMembership(bool withMembership)
        => Assert.Equal(
            OpStatus.Invalid,
            RoomAuthorizer.ResolveAddMembersAccess(
                Perms(true),
                OrganizationRole.Admin,
                Room(RoomKind.Direct),
                withMembership ? Membership(RoomMemberRole.Owner) : null));

    [Fact]
    public void ArchivedPublicChannel_OwnerWithPermission_ReturnsForbidden()
        => Assert.Equal(
            OpStatus.Forbidden,
            RoomAuthorizer.ResolveAddMembersAccess(Perms(true), OrganizationRole.Member, Room(RoomKind.PublicChannel, archived: true), Membership(RoomMemberRole.Owner)));

    [Fact]
    public void PublicChannel_RoomOwnerWithPermission_ReturnsOk()
        => Assert.Equal(
            OpStatus.Ok,
            RoomAuthorizer.ResolveAddMembersAccess(Perms(true), OrganizationRole.Member, Room(RoomKind.PublicChannel), Membership(RoomMemberRole.Owner)));

    [Fact]
    public void PublicChannel_ModeratorWithPermission_ReturnsOk()
        => Assert.Equal(
            OpStatus.Ok,
            RoomAuthorizer.ResolveAddMembersAccess(Perms(true), OrganizationRole.Member, Room(RoomKind.PublicChannel), Membership(RoomMemberRole.Moderator)));

    [Fact]
    public void PublicChannel_ModeratorWithoutPermission_ReturnsForbidden()
        => Assert.Equal(
            OpStatus.Forbidden,
            RoomAuthorizer.ResolveAddMembersAccess(Perms(false), OrganizationRole.Member, Room(RoomKind.PublicChannel), Membership(RoomMemberRole.Moderator)));

    [Fact]
    public void PublicChannel_PlainRoomMember_ReturnsForbidden()
        => Assert.Equal(
            OpStatus.Forbidden,
            RoomAuthorizer.ResolveAddMembersAccess(Perms(true), OrganizationRole.Member, Room(RoomKind.PublicChannel), Membership(RoomMemberRole.Member)));

    [Theory]
    [InlineData(OrganizationRole.Admin)]
    [InlineData(OrganizationRole.Owner)]
    public void PublicChannel_OrganizationAdminOrOwnerNotMember_ReturnsOk(OrganizationRole role)
        => Assert.Equal(OpStatus.Ok, RoomAuthorizer.ResolveAddMembersAccess(Perms(false), role, Room(RoomKind.PublicChannel), null));

    [Fact]
    public void PublicChannel_OrganizationMemberNotMember_ReturnsForbidden()
        => Assert.Equal(
            OpStatus.Forbidden,
            RoomAuthorizer.ResolveAddMembersAccess(Perms(true), OrganizationRole.Member, Room(RoomKind.PublicChannel), null));

    [Fact]
    public void PrivateChannel_OrganizationAdminWhoIsPlainRoomMember_ReturnsForbidden()
        => Assert.Equal(
            OpStatus.Forbidden,
            RoomAuthorizer.ResolveAddMembersAccess(Perms(true), OrganizationRole.Admin, Room(RoomKind.PrivateChannel), Membership(RoomMemberRole.Member)));

    private static RoomRecord Room(RoomKind kind, bool archived = false)
        => new()
        {
            OrganizationId = s_organization,
            Id = s_room,
            Kind = kind,
            Name = "room",
            CreatedBy = s_caller,
            CreatedAt = DateTimeOffset.UnixEpoch,
            ArchivedAt = archived ? DateTimeOffset.UnixEpoch : null,
        };

    private static RoomMemberRecord Membership(RoomMemberRole role)
        => new()
        {
            OrganizationId = s_organization,
            RoomId = s_room,
            MemberId = s_caller,
            Role = role,
            JoinedAt = DateTimeOffset.UnixEpoch,
        };

    private static EffectivePermissionSet Perms(bool manageMembers)
        => EffectivePermissionSet.FromDefinitions(
        [
            new OrganizationRoleDefinition
            {
                OrganizationId = s_organization,
                Id = RoleId.NewVersion7(),
                Slug = "member",
                DisplayName = "Member",
                Priority = 100,
                AuthorityTier = PermissionLevel.USER,
                IsSystem = true,
                Permissions = manageMembers ? [Permissions.SessionManageOwn, Permissions.ChatRoomManageMembers] : [Permissions.SessionManageOwn],
                Inherits = [],
                CreatedAt = DateTimeOffset.UnixEpoch,
            },
        ]);
}
