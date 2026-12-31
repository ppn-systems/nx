// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Application.Tests.Chat.Messages.Sending;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Xunit;

namespace Nx.Application.Tests.Identity.Roles;

/// <summary>Pins which system roles may remove other members' messages (<c>chat.message.delete_any</c>) and how the room gate combines with it.</summary>
public sealed class SystemRoleMessageModerationMatrixTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void SystemRoles_ChatMessageDeleteAny_IsHeldOnlyByOwnerAndAdministrator()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organization, s_now);

        HashSet<string> holders = [];
        foreach (OrganizationRoleDefinition role in roles)
        {
            EffectivePermissionSet set = EffectivePermissionSet.FromDefinitions([role]);
            if (set.HasPermission(Permissions.ChatMessageDeleteAny))
            {
                _ = holders.Add(role.Slug);
            }
        }

        // Supervisor intentionally excluded: moderation of others' messages is an Organization Admin power (prompt 185).
        Assert.Equal(new HashSet<string> { SystemRoleCatalog.OwnerSlug, SystemRoleCatalog.AdminSlug }, holders);
        Assert.DoesNotContain(SystemRoleCatalog.MemberSlug, holders);
    }

    [Fact]
    public void RoomAuthorizer_CanRemoveOthersMessages_RoomModeratorWithMemberRole_IsFalse()
    {
        EffectivePermissionSet member = this.PermissionsOf(SystemRoleCatalog.MemberSlug);

        Assert.False(RoomAuthorizer.CanRemoveOthersMessages(member, OrganizationRole.Member, Room(RoomKind.PublicChannel), Membership(RoomMemberRole.Moderator)));
    }

    [Fact]
    public void RoomAuthorizer_CanRemoveOthersMessages_RoomModeratorWithCustomRoleHoldingDeleteAny_IsTrue()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        OrganizationRoleDefinition memberRole = SystemRoleCatalog.CreateSystemRoles(organization, s_now).Single(static r => r.Slug == SystemRoleCatalog.MemberSlug);
        OrganizationRoleDefinition custom = memberRole with
        {
            Id = RoleId.NewVersion7(),
            Slug = "room-moderator",
            IsSystem = false,
            Permissions = [.. memberRole.Permissions, Permissions.ChatMessageDeleteAny],
        };
        EffectivePermissionSet set = EffectivePermissionSet.FromDefinitions([memberRole, custom]);

        Assert.True(RoomAuthorizer.CanRemoveOthersMessages(set, OrganizationRole.Member, Room(RoomKind.PublicChannel), Membership(RoomMemberRole.Moderator)));
        Assert.False(RoomAuthorizer.CanRemoveOthersMessages(set, OrganizationRole.Member, Room(RoomKind.PublicChannel), Membership(RoomMemberRole.Member)));
    }

    [Fact]
    public void RoomAuthorizer_CanRemoveOthersMessages_AdminWhoIsPlainRoomMember_IsTrue_AndDirectRoomIsFalse()
    {
        EffectivePermissionSet admin = this.PermissionsOf(SystemRoleCatalog.AdminSlug);

        Assert.True(RoomAuthorizer.CanRemoveOthersMessages(admin, OrganizationRole.Admin, Room(RoomKind.PrivateChannel), Membership(RoomMemberRole.Member)));
        Assert.False(RoomAuthorizer.CanRemoveOthersMessages(admin, OrganizationRole.Admin, Room(RoomKind.Direct), Membership(RoomMemberRole.Member)));
        Assert.False(RoomAuthorizer.CanRemoveOthersMessages(admin, OrganizationRole.Admin, Room(RoomKind.PrivateChannel), null));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task EnsureSystemRole_StaleSupervisorRow_IsSyncedToCatalog_AndCustomRoleIsUntouched()
    {
        SendPathHarness db = await SendPathHarness.StartAsync().ConfigureAwait(true);
        await using (db.ConfigureAwait(true))
        {
            (OrganizationId organization, List<MemberId> members) = await db.SeedOrganizationAsync("ensure", 2).ConfigureAwait(true);
            IReadOnlyList<OrganizationRoleDefinition> seeded = SystemRoleCatalog.CreateSystemRoles(organization, db.Now);
            OrganizationRoleDefinition supervisor = seeded.Single(static r => r.Slug == SystemRoleCatalog.SupervisorSlug);
            OrganizationRoleDefinition member = seeded.Single(static r => r.Slug == SystemRoleCatalog.MemberSlug);

            // Simulate a stale row written by an older catalog (Supervisor still holding chat.*), plus a custom role that must never be synced.
            string[] stale = [.. supervisor.Permissions.Where(static p => !p.StartsWith("chat.", StringComparison.Ordinal)), "chat.*"];
            await using (NpgsqlCommand custom = db.Admin.CreateCommand(
                """
                INSERT INTO organization_role (organization_id, id, slug, display_name, priority, authority_tier, is_system, permissions)
                VALUES ($1, $2, 'supervisor-lead', 'Supervisor Lead', 150, 3, false, ARRAY['chat.*']);
                """))
            {
                _ = custom.Parameters.AddWithValue(organization.Value);
                _ = custom.Parameters.AddWithValue(Guid.NewGuid());
                _ = await custom.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            await db.Identity.Roles.EnsureSystemRolesSeededAsync(organization, [supervisor with { Permissions = stale }, member]).ConfigureAwait(true);

            // members[0] holds the (stale) Supervisor role, members[1] does not.
            await using (NpgsqlCommand assign = db.Admin.CreateCommand("INSERT INTO member_role (organization_id, member_id, role_id) VALUES ($1, $2, $3);"))
            {
                _ = assign.Parameters.AddWithValue(organization.Value);
                _ = assign.Parameters.AddWithValue(members[0].Value);
                _ = assign.Parameters.AddWithValue(supervisor.Id.Value);
                _ = await assign.ExecuteNonQueryAsync().ConfigureAwait(true);
            }

            int holderBefore = await EpochAsync(members[0]).ConfigureAwait(true);
            int nonHolderBefore = await EpochAsync(members[1]).ConfigureAwait(true);

            // A later seed with the current catalog corrects the stale system row only.
            await db.Identity.Roles.EnsureSystemRolesSeededAsync(organization, seeded).ConfigureAwait(true);

            Assert.Equal(holderBefore + 1, await EpochAsync(members[0]).ConfigureAwait(true));
            Assert.Equal(nonHolderBefore, await EpochAsync(members[1]).ConfigureAwait(true));

            // A second, no-op seed changes nothing and must not bump again.
            await db.Identity.Roles.EnsureSystemRolesSeededAsync(organization, seeded).ConfigureAwait(true);
            Assert.Equal(holderBefore + 1, await EpochAsync(members[0]).ConfigureAwait(true));
            Assert.Equal(nonHolderBefore, await EpochAsync(members[1]).ConfigureAwait(true));

            IReadOnlyList<OrganizationRoleDefinition> stored = await db.Identity.Roles.ListOrganizationRolesAsync(organization).ConfigureAwait(true);
            OrganizationRoleDefinition storedSupervisor = stored.Single(static r => r.Slug == SystemRoleCatalog.SupervisorSlug);
            Assert.Equal(supervisor.Permissions, storedSupervisor.Permissions);
            Assert.DoesNotContain("chat.*", storedSupervisor.Permissions);
            OrganizationRoleDefinition storedCustom = stored.Single(static r => r.Slug == "supervisor-lead");
            Assert.False(storedCustom.IsSystem);
            Assert.Equal(["chat.*"], storedCustom.Permissions);

            async Task<int> EpochAsync(MemberId member)
                => await db.AdminScalarAsync<int>("SELECT permission_epoch FROM member WHERE organization_id = $1 AND id = $2", organization.Value, member.Value).ConfigureAwait(true);
        }
    }

    private static RoomRecord Room(RoomKind kind)
        => new() { OrganizationId = OrganizationId.NewVersion7(), Id = RoomId.NewVersion7(), Kind = kind, CreatedBy = MemberId.NewVersion7() };

    private static RoomMemberRecord Membership(RoomMemberRole role)
        => new() { OrganizationId = OrganizationId.NewVersion7(), RoomId = RoomId.NewVersion7(), MemberId = MemberId.NewVersion7(), Role = role, JoinedAt = s_now };

    private EffectivePermissionSet PermissionsOf(string slug)
    {
        OrganizationRoleDefinition role = SystemRoleCatalog.CreateSystemRoles(OrganizationId.NewVersion7(), s_now).Single(r => r.Slug == slug);
        return EffectivePermissionSet.FromDefinitions([role]);
    }
}
