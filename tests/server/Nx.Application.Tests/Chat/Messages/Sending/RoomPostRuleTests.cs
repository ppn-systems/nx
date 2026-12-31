// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Chat.Rooms;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Xunit;

namespace Nx.Application.Tests.Chat.Messages.Sending;

/// <summary>Pins the single room-level post rule shared by <see cref="RoomAuthorizer"/>, the Postgres timeline store and the in-memory double.</summary>
public sealed class RoomPostRuleTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private static readonly RoomKind[] s_kinds = [RoomKind.Direct, RoomKind.PublicChannel, RoomKind.PrivateChannel];
    private static readonly RoomPostPolicy[] s_policies = [RoomPostPolicy.AllMembers, RoomPostPolicy.ModeratorsOnly];
    private static readonly RoomMemberRole[] s_roles = [RoomMemberRole.Member, RoomMemberRole.Moderator, RoomMemberRole.Owner];

    [Theory]
    [InlineData(RoomKind.Direct, RoomPostPolicy.AllMembers, RoomMemberRole.Member, true, true)]
    [InlineData(RoomKind.Direct, RoomPostPolicy.AllMembers, RoomMemberRole.Member, false, true)]
    [InlineData(RoomKind.Direct, RoomPostPolicy.AllMembers, RoomMemberRole.Moderator, true, true)]
    [InlineData(RoomKind.Direct, RoomPostPolicy.AllMembers, RoomMemberRole.Moderator, false, true)]
    [InlineData(RoomKind.Direct, RoomPostPolicy.AllMembers, RoomMemberRole.Owner, true, true)]
    [InlineData(RoomKind.Direct, RoomPostPolicy.AllMembers, RoomMemberRole.Owner, false, true)]
    [InlineData(RoomKind.Direct, RoomPostPolicy.ModeratorsOnly, RoomMemberRole.Member, true, false)]
    [InlineData(RoomKind.Direct, RoomPostPolicy.ModeratorsOnly, RoomMemberRole.Member, false, false)]
    [InlineData(RoomKind.Direct, RoomPostPolicy.ModeratorsOnly, RoomMemberRole.Moderator, true, true)]
    [InlineData(RoomKind.Direct, RoomPostPolicy.ModeratorsOnly, RoomMemberRole.Moderator, false, true)]
    [InlineData(RoomKind.Direct, RoomPostPolicy.ModeratorsOnly, RoomMemberRole.Owner, true, true)]
    [InlineData(RoomKind.Direct, RoomPostPolicy.ModeratorsOnly, RoomMemberRole.Owner, false, true)]
    [InlineData(RoomKind.PublicChannel, RoomPostPolicy.AllMembers, RoomMemberRole.Member, true, true)]
    [InlineData(RoomKind.PublicChannel, RoomPostPolicy.AllMembers, RoomMemberRole.Member, false, false)]
    [InlineData(RoomKind.PublicChannel, RoomPostPolicy.AllMembers, RoomMemberRole.Moderator, true, true)]
    [InlineData(RoomKind.PublicChannel, RoomPostPolicy.AllMembers, RoomMemberRole.Moderator, false, true)]
    [InlineData(RoomKind.PublicChannel, RoomPostPolicy.AllMembers, RoomMemberRole.Owner, true, true)]
    [InlineData(RoomKind.PublicChannel, RoomPostPolicy.AllMembers, RoomMemberRole.Owner, false, true)]
    [InlineData(RoomKind.PublicChannel, RoomPostPolicy.ModeratorsOnly, RoomMemberRole.Member, true, false)]
    [InlineData(RoomKind.PublicChannel, RoomPostPolicy.ModeratorsOnly, RoomMemberRole.Member, false, false)]
    [InlineData(RoomKind.PublicChannel, RoomPostPolicy.ModeratorsOnly, RoomMemberRole.Moderator, true, true)]
    [InlineData(RoomKind.PublicChannel, RoomPostPolicy.ModeratorsOnly, RoomMemberRole.Moderator, false, true)]
    [InlineData(RoomKind.PublicChannel, RoomPostPolicy.ModeratorsOnly, RoomMemberRole.Owner, true, true)]
    [InlineData(RoomKind.PublicChannel, RoomPostPolicy.ModeratorsOnly, RoomMemberRole.Owner, false, true)]
    [InlineData(RoomKind.PrivateChannel, RoomPostPolicy.AllMembers, RoomMemberRole.Member, true, true)]
    [InlineData(RoomKind.PrivateChannel, RoomPostPolicy.AllMembers, RoomMemberRole.Member, false, false)]
    [InlineData(RoomKind.PrivateChannel, RoomPostPolicy.AllMembers, RoomMemberRole.Moderator, true, true)]
    [InlineData(RoomKind.PrivateChannel, RoomPostPolicy.AllMembers, RoomMemberRole.Moderator, false, true)]
    [InlineData(RoomKind.PrivateChannel, RoomPostPolicy.AllMembers, RoomMemberRole.Owner, true, true)]
    [InlineData(RoomKind.PrivateChannel, RoomPostPolicy.AllMembers, RoomMemberRole.Owner, false, true)]
    [InlineData(RoomKind.PrivateChannel, RoomPostPolicy.ModeratorsOnly, RoomMemberRole.Member, true, false)]
    [InlineData(RoomKind.PrivateChannel, RoomPostPolicy.ModeratorsOnly, RoomMemberRole.Member, false, false)]
    [InlineData(RoomKind.PrivateChannel, RoomPostPolicy.ModeratorsOnly, RoomMemberRole.Moderator, true, true)]
    [InlineData(RoomKind.PrivateChannel, RoomPostPolicy.ModeratorsOnly, RoomMemberRole.Moderator, false, true)]
    [InlineData(RoomKind.PrivateChannel, RoomPostPolicy.ModeratorsOnly, RoomMemberRole.Owner, true, true)]
    [InlineData(RoomKind.PrivateChannel, RoomPostPolicy.ModeratorsOnly, RoomMemberRole.Owner, false, true)]
    public void CanPostUnderRoomPolicy_DefinedInputs_MatchTruthTable(
        RoomKind kind,
        RoomPostPolicy policy,
        RoomMemberRole role,
        bool hasSendMessages,
        bool expected)
    {
        RoomMemberPermissions permissions = hasSendMessages ? RoomMemberPermissions.All : RoomMemberPermissions.None;
        Assert.Equal(expected, RoomAuthorizer.CanPostUnderRoomPolicy(kind, policy, permissions, role));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(255)]
    public void CanPostUnderRoomPolicy_UndefinedPolicy_ReturnsFalse(int rawPolicy)
    {
        foreach (RoomKind kind in s_kinds)
        {
            foreach (RoomMemberRole role in s_roles)
            {
                Assert.False(RoomAuthorizer.CanPostUnderRoomPolicy(kind, (RoomPostPolicy)rawPolicy, RoomMemberPermissions.All, role));
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void CanPostUnderRoomPolicy_ModeratorsOnlyAndUndefinedRole_ReturnsFalse(int rawRole)
    {
        foreach (RoomKind kind in s_kinds)
        {
            Assert.False(RoomAuthorizer.CanPostUnderRoomPolicy(kind, RoomPostPolicy.ModeratorsOnly, RoomMemberPermissions.All, (RoomMemberRole)rawRole));
            Assert.True(RoomAuthorizer.CanPostUnderRoomPolicy(kind, RoomPostPolicy.AllMembers, RoomMemberPermissions.All, (RoomMemberRole)rawRole));
        }
    }

    [Fact]
    public void CanPostMessage_MatchesPolicyRuleForAllDefinedInputs()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        EffectivePermissionSet perms = EffectivePermissionSet.FromDefinitions([FindRole(organization, SystemRoleCatalog.MemberSlug)]);
        Assert.True(perms.HasPermission(Permissions.ChatMessagePost));

        foreach (RoomKind kind in s_kinds)
        {
            foreach (RoomPostPolicy policy in s_policies)
            {
                foreach (RoomMemberRole role in s_roles)
                {
                    foreach (RoomMemberPermissions memberPerms in new[] { RoomMemberPermissions.All, RoomMemberPermissions.None })
                    {
                        RoomRecord room = NewRoom(organization, kind, policy, memberPerms);
                        RoomMemberRecord membership = NewMembership(room, role);
                        Assert.Equal(
                            RoomAuthorizer.CanPostUnderRoomPolicy(kind, policy, memberPerms, role),
                            RoomAuthorizer.CanPostMessage(perms, room, membership));
                    }
                }
            }
        }
    }

    [Fact]
    public void CanPostMessage_MissingMembershipOrChatMessagePostPermission_ReturnsFalse()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        EffectivePermissionSet memberPerms = EffectivePermissionSet.FromDefinitions([FindRole(organization, SystemRoleCatalog.MemberSlug)]);
        EffectivePermissionSet readOnlyPerms = EffectivePermissionSet.FromDefinitions([FindRole(organization, SystemRoleCatalog.ReadOnlySlug)]);
        Assert.False(readOnlyPerms.HasPermission(Permissions.ChatMessagePost));

        RoomRecord room = NewRoom(organization, RoomKind.PublicChannel, RoomPostPolicy.AllMembers, RoomMemberPermissions.All);

        Assert.False(RoomAuthorizer.CanPostMessage(memberPerms, room, null));
        Assert.False(RoomAuthorizer.CanPostMessage(readOnlyPerms, room, NewMembership(room, RoomMemberRole.Owner)));
        Assert.True(RoomAuthorizer.CanPostMessage(memberPerms, room, NewMembership(room, RoomMemberRole.Owner)));
    }

    private static OrganizationRoleDefinition FindRole(OrganizationId organization, string slug)
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organization, s_now);
        for (int i = 0; i < roles.Count; i++)
        {
            if (string.Equals(roles[i].Slug, slug, StringComparison.Ordinal))
            {
                return roles[i];
            }
        }

        throw new InvalidOperationException($"Missing role '{slug}'.");
    }

    private static RoomRecord NewRoom(OrganizationId organization, RoomKind kind, RoomPostPolicy policy, RoomMemberPermissions memberPermissions) => new()
    {
        OrganizationId = organization,
        Id = RoomId.NewVersion7(),
        Kind = kind,
        Name = "post-rule",
        PostPolicy = policy,
        MemberPermissions = memberPermissions,
        CreatedBy = MemberId.NewVersion7(),
        CreatedAt = s_now,
    };

    private static RoomMemberRecord NewMembership(RoomRecord room, RoomMemberRole role) => new()
    {
        OrganizationId = room.OrganizationId,
        RoomId = room.Id,
        MemberId = MemberId.NewVersion7(),
        Role = role,
        JoinedAt = s_now,
    };
}
