// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Linq;
using System.Text;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Socket.Identity.Abstractions;
using Nx.Web.Tests.People;
using Nx.Web.ViewModels.Screens.Access;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Screens.People.Bulk;
using Xunit;

namespace Nx.Web.Tests.Access;

/// <summary>Roles with a staff record node are offered to a standing owner alone, whoever else holds the node.</summary>
public sealed class StaffRoleRuleTests
{
    private static readonly string[] s_nodes = ["staff.record.read", "staff.record.manage", "staff.record.reveal"];

    private static readonly OrganizationRoleDefinitionWire[] s_roles =
    [
        Role("owner", 255, ["*", .. s_nodes]),
        Role("admin", 200, ["organization.*"]),
        Role("hr", 50, [.. s_nodes]),
        Role("hr_lead", 60, [], "hr"),
        Role("teacher", 10, ["chat.message.post"]),
    ];

    [Fact]
    public void AnAdministratorHoldingTheNodes_CanGiveNoStaffRole_AndStillActsOnItsHolder()
    {
        RoleAuthority authority = new(s_roles, ["admin", "hr"], static _ => true);

        Assert.All(s_nodes, node => Assert.False(authority.CanGrant(node)));
        Assert.False(authority.CanGrantRole(s_roles[2]));
        Assert.False(authority.CanGrantRole(s_roles[3]));
        Assert.False(authority.CanGive(["teacher", "hr_lead"]));
        Assert.True(authority.CanGive(["teacher"]));
        Assert.True(authority.CanActOn(["hr"]));
    }

    [Fact]
    public void AStandingOwner_CanGiveEveryStaffRole()
    {
        RoleAuthority authority = new(s_roles, ["owner"], static _ => true);

        Assert.All(s_nodes, node => Assert.True(authority.CanGrant(node)));
        Assert.True(authority.CanGrantRole(s_roles[3]));
        Assert.True(authority.CanGive(["hr", "hr_lead"]));
    }

    [Fact]
    public async Task TheRoleEditor_OffersAnAdministratorNoStaffRoleOrNode_AndSaysAnOwnerGrantsThem()
    {
        RolesScreen screen = Screen();
        await screen.LoadAsync();
        // The screen reads the caller's roles from the member list; without it rank blocks nothing, the nodes still do.
        Assert.False(screen.CanEdit(s_roles[2]));
        Assert.False(screen.CanEdit(s_roles[3]));
        Assert.False(screen.CanDelete(s_roles[2]));
        Assert.Equal("Roles_Locked_OwnerOnly", screen.LockedReasonKey(s_roles[2]));
        Assert.True(screen.CanEdit(s_roles[4]));

        screen.OpenCreate();

        Assert.All(s_nodes, node => Assert.False(screen.CanToggle(node)));
        Assert.All(s_nodes, node => Assert.Equal("Roles_Blocked_OwnerOnly", screen.BlockedReasonKey(node)));
        Assert.False(screen.CanToggleInherit(s_roles[2]));
        Assert.False(screen.CanToggleInherit(s_roles[3]));
        Assert.True(screen.CanToggleInherit(s_roles[4]));
    }

    [Fact]
    public async Task TheBulkDialogAndTheImportPreview_OfferAnAdministratorNoStaffRole()
    {
        FakeMembers fake = new();
        _ = fake.Client.Roles.ListOrganizationRolesAsync(Arg.Any<System.Threading.CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, s_roles)));
        _ = fake.Add("Lan", "lan@acme.vn", roles: ["hr"]);
        _ = fake.Add("Minh", "minh@acme.vn", roles: []);
        MembersScreen screen = await fake.ScreenAsync().ConfigureAwait(true);

        Assert.Equal(["teacher"], screen.Bulk.GivableRoles.Select(static r => r.Slug));

        screen.Bulk.SetAllVisible(true);
        screen.Bulk.Open(BulkAction.AddRole);
        screen.Bulk.RoleSlug = "teacher";

        Assert.DoesNotContain(screen.Bulk.Targets, static m => m.DisplayName == "Lan");
        Assert.Contains(screen.Bulk.Targets, static m => m.DisplayName == "Minh");
        Assert.Contains(screen.Bulk.Skipped, static s => s.Member.DisplayName == "Lan" && s.ReasonKey == "Bulk_Skip_OwnerOnly");

        screen.Bulk.Close();
        screen.Import.Open();
        await screen.Import.LoadFileAsync(Encoding.UTF8.GetBytes("name,email,roles\nAn,an@acme.vn,hr\nB,b@acme.vn,teacher")).ConfigureAwait(true);

        Assert.Equal([false, true], screen.Import.Lines.Select(static l => l.IsValid));
    }

    private static RolesScreen Screen()
    {
        IRoleSocketClient client = Substitute.For<IRoleSocketClient>();
        _ = client.ListOrganizationRolesAsync(Arg.Any<System.Threading.CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, s_roles)));
        return new RolesScreen(() => client, static _ => true);
    }

    private static OrganizationRoleDefinitionWire Role(string slug, short priority, string[] permissions, params string[] inherits)
        => new() { Slug = slug, DisplayName = slug, Priority = priority, Permissions = permissions, Inherits = inherits };
}
