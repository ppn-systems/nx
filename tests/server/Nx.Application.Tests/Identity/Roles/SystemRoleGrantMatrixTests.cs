// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nalix.Abstractions.Security;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Xunit;

namespace Nx.Application.Tests.Identity.Roles;

/// <summary>Pins the built-in system role grant matrix, in particular the narrowed Supervisor role (prompt 185).</summary>
public sealed class SystemRoleGrantMatrixTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Supervisor_HoldsOnlyMemberLevelChatAndOmnichannel()
    {
        EffectivePermissionSet supervisor = this.PermissionsOf(SystemRoleCatalog.SupervisorSlug);

        string[] granted =
        [
            Permissions.ChatDirectOpen,
            Permissions.ChatChannelJoinPublic,
            Permissions.ChatChannelCreatePublic,
            Permissions.ChatChannelCreatePrivate,
            Permissions.ChatMessagePost,
            Permissions.ChatMessageEditOwn,
            Permissions.ChatMessageDeleteOwn,
            Permissions.ChatMessagePin,
            Permissions.ChatMentionAll,
            Permissions.ChatRoomManageMembers,
            "omnichannel.conversation.read",
            "omnichannel.conversation.handle",
            "omnichannel.conversation.assign",
            "omnichannel.note.write",
            "omnichannel.quick_reply.manage",
            Permissions.OrganizationMemberRead,
            Permissions.OrganizationRoleRead,
        ];
        foreach (string node in granted)
        {
            Assert.True(supervisor.HasPermission(node), $"Supervisor should hold {node}.");
        }

        string[] denied =
        [
            Permissions.ChatMessageDeleteAny,
            "chat.room.manage_settings",
            Permissions.ComplianceOverseeRead,
            Permissions.ComplianceAuditRead,
            Permissions.ComplianceExport,
            Permissions.ComplianceErase,
            Permissions.OmnichannelFriendRequestSend,
            "organization.member.create",
            "organization.role.assign",
            "organization.settings.manage",
        ];
        foreach (string node in denied)
        {
            Assert.False(supervisor.HasPermission(node), $"Supervisor must not hold {node}.");
        }
    }

    [Fact]
    public void Supervisor_ChatGrantsEqualMemberChatGrantsExactly()
    {
        string[] supervisorChat = ChatEntries(this.RoleOf(SystemRoleCatalog.SupervisorSlug));
        string[] memberChat = ChatEntries(this.RoleOf(SystemRoleCatalog.MemberSlug));

        Assert.DoesNotContain("chat.*", supervisorChat);
        Assert.Equal(memberChat, supervisorChat);

        static string[] ChatEntries(OrganizationRoleDefinition role)
            => [.. role.Permissions.Where(static p => p.StartsWith("chat.", StringComparison.Ordinal)).OrderBy(static p => p, StringComparer.Ordinal)];
    }

    [Fact]
    public void OnlyOwnerAndAdministrator_HoldChatMessageDeleteAny_AndNoRoleExceptAuditorHoldsOversee()
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(OrganizationId.NewVersion7(), s_now);
        Assert.Equal(8, roles.Count);

        Assert.Equal(
            new HashSet<string> { SystemRoleCatalog.OwnerSlug, SystemRoleCatalog.AdminSlug },
            HoldersOf(roles, Permissions.ChatMessageDeleteAny));
        Assert.Equal(
            new HashSet<string> { SystemRoleCatalog.AuditorSlug },
            HoldersOf(roles, Permissions.ComplianceOverseeRead));
        Assert.Equal(
            new HashSet<string> { SystemRoleCatalog.OwnerSlug, SystemRoleCatalog.AdminSlug },
            HoldersOf(roles, Permissions.ComplianceErase));
        Assert.Equal(
            new HashSet<string> { SystemRoleCatalog.OwnerSlug, SystemRoleCatalog.AdminSlug },
            HoldersOf(roles, Permissions.OmnichannelFriendRequestSend));

        static HashSet<string> HoldersOf(IReadOnlyList<OrganizationRoleDefinition> all, string node)
        {
            HashSet<string> holders = [];
            foreach (OrganizationRoleDefinition role in all)
            {
                if (EffectivePermissionSet.FromDefinitions([role]).HasPermission(node))
                {
                    _ = holders.Add(role.Slug);
                }
            }

            return holders;
        }
    }

    [Fact]
    public void Supervisor_RolePriorityAndTier_Unchanged()
    {
        OrganizationRoleDefinition supervisor = this.RoleOf(SystemRoleCatalog.SupervisorSlug);
        OrganizationRoleDefinition admin = this.RoleOf(SystemRoleCatalog.AdminSlug);
        OrganizationRoleDefinition auditor = this.RoleOf(SystemRoleCatalog.AuditorSlug);

        Assert.Equal(160, supervisor.Priority);
        Assert.Equal(PermissionLevel.SUPERVISOR, supervisor.AuthorityTier);
        Assert.Equal(200, admin.Priority);
        Assert.Equal(155, auditor.Priority);
        Assert.True(supervisor.Priority < admin.Priority);
        Assert.True(supervisor.Priority > auditor.Priority);

        EffectivePermissionSet supervisorSet = EffectivePermissionSet.FromDefinitions([supervisor]);
        Assert.True(RoleAuthorizationPolicy.HasStrictPriorityAuthority(supervisorSet, auditor.Priority));
        Assert.False(RoleAuthorizationPolicy.HasStrictPriorityAuthority(supervisorSet, admin.Priority));
        Assert.False(RoleAuthorizationPolicy.HasStrictPriorityAuthority(supervisorSet, supervisor.Priority));
    }

    private OrganizationRoleDefinition RoleOf(string slug)
        => SystemRoleCatalog.CreateSystemRoles(OrganizationId.NewVersion7(), s_now).Single(r => r.Slug == slug);

    private EffectivePermissionSet PermissionsOf(string slug)
        => EffectivePermissionSet.FromDefinitions([this.RoleOf(slug)]);
}
