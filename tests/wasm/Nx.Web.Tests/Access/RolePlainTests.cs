// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Web.ViewModels.Screens.Access;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Access;

/// <summary>A role made by name and one question: the portal chooses the code and the rank, and never more than asked.</summary>
public sealed class RolePlainTests
{
    private static readonly Guid s_self = Guid.CreateVersion7();

    private static readonly OrganizationRoleDefinitionWire[] s_roles =
    [
        Role("owner", 255, system: true, "*", "compliance.erase"),
        Role("admin", 200, system: true, "organization.member.read", "organization.member.update", "organization.role.manage"),
        Role("chief", 210, system: false, "chat.message.post"),
        Role("lead", 50, system: false, "chat.message.post", "compliance.oversee.read", "compliance.audit.read"),
        Role("clerk", 8, system: false, "chat.message.post"),
    ];

    private static readonly string[] s_held =
    [
        AdminPermissions.MemberRead, AdminPermissions.MemberUpdate, AdminPermissions.RoleRead, AdminPermissions.RoleManage,
        "chat.message.post", "compliance.audit.read", "compliance.oversee.read",
    ];

    [Theory]
    [InlineData("owner")]
    [InlineData("chief")]
    public async Task TheAnswer_GivesTheRank_ToWhoeverRanksAboveTheManagingLevel(string own)
    {
        RolesScreen screen = await LoadAsync(own, Roles());
        screen.OpenCreate();
        Assert.Equal((short)10, screen.Draft!.Priority);
        Assert.True(screen.CanManageAccountsAnswer);

        screen.SetManagesAccounts(true);
        Assert.Equal((short)200, screen.Draft.Priority);

        screen.SetManagesAccounts(false);
        Assert.Equal((short)10, screen.Draft.Priority);
    }

    [Fact]
    public async Task AnAdministratorAtTheManagingLevel_CannotAnswerYes()
    {
        RolesScreen screen = await LoadAsync("admin", Roles());
        screen.OpenCreate();

        screen.SetManagesAccounts(true);

        Assert.False(screen.CanManageAccountsAnswer);
        Assert.Equal((short)10, screen.Draft!.Priority);
    }

    [Fact]
    public async Task AMemberRankedBelowTen_GivesARankBelowTheirOwn()
    {
        RolesScreen screen = await LoadAsync("clerk", Roles());

        screen.OpenCreate();

        Assert.Equal((short)7, screen.Draft!.Priority);
    }

    [Fact]
    public async Task APresentRole_KeepsItsRank_UntilTheAnswerChanges_AndAgainWhenItChangesBack()
    {
        IRoleSocketClient roles = Roles();
        AnswerUpsert(roles, OpStatus.Ok);
        RolesScreen screen = await LoadAsync("owner", roles);
        screen.OpenEdit(screen.Role("lead")!);

        screen.SetName("Trưởng ca");
        screen.SetManagesAccounts(false);
        Assert.Equal((short)50, screen.Draft!.Priority);
        screen.SetManagesAccounts(true);
        Assert.Equal((short)200, screen.Draft.Priority);
        screen.SetManagesAccounts(false);

        Assert.True(await screen.SaveAsync());
        _ = await roles.Received(1).UpsertOrganizationRoleAsync(
            "lead", "Trưởng ca", 50, Arg.Any<string[]>(), Arg.Any<string[]>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task APermissionThatNeedsTheAnswer_NeverRaisesTheRank()
    {
        RolesScreen screen = await LoadAsync("owner", Roles());
        screen.OpenCreate();

        screen.SetGroup(screen.EditorCatalog.Single(static g => g.Key == "people"), true);

        Assert.Contains("organization.member.create", screen.Draft!.Permissions);
        Assert.Equal((short)10, screen.Draft.Priority);
        Assert.NotEmpty(RolesScreen.RankBlocked(screen.Draft.Permissions, screen.Draft.Priority));
    }

    [Fact]
    public async Task ATypedRankAtOrAboveTheMakers_IsNotSent()
    {
        RolesScreen screen = await LoadAsync("chief", Roles());
        screen.OpenCreate();
        screen.SetName("Cao");
        screen.Draft!.Priority = 210;

        Assert.False(await screen.ReviewAsync());
        Assert.Equal("Roles_Error_Rank", screen.EditorErrorKey);
    }

    [Fact]
    public async Task OverseeRead_IsNeverChosenByACopyAStartOrAGroup()
    {
        RolesScreen screen = await LoadAsync("owner", Roles());

        screen.OpenCopy(screen.Role("lead")!);
        Assert.Contains("compliance.audit.read", screen.Draft!.Permissions);
        Assert.DoesNotContain("compliance.oversee.read", screen.Draft.Permissions);
        Assert.Contains(screen.Draft.Omitted, static o => o.Node == "compliance.oversee.read");

        screen.OpenCreate();
        screen.StartFrom(screen.Role("lead"));
        Assert.DoesNotContain("compliance.oversee.read", screen.Draft!.Permissions);

        screen.SetGroup(screen.EditorCatalog.Single(static g => g.Key == "compliance"), true);
        Assert.Contains("compliance.export", screen.Draft.Permissions);
        Assert.DoesNotContain("compliance.oversee.read", screen.Draft.Permissions);
    }

    [Fact]
    public async Task StartingFromARole_AndFromNothingAgain_KeepsTheNameAndTheAnswer()
    {
        RolesScreen screen = await LoadAsync("owner", Roles());
        screen.OpenCreate();
        screen.SetName("Ca tối");
        screen.SetManagesAccounts(true);

        screen.StartFrom(screen.Role("admin"));
        Assert.NotEmpty(screen.Draft!.Permissions);
        screen.StartFrom(null);

        Assert.Empty(screen.Draft.Permissions);
        Assert.Null(screen.Draft.CopiedFrom);
        Assert.Equal("Ca tối", screen.Draft.DisplayName);
        Assert.Equal((short)200, screen.Draft.Priority);
    }

    [Theory]
    [InlineData("Trưởng ca Đêm!", "truong-ca-dem")]
    [InlineData("  Kho  (hàng) 2 ", "kho-hang-2")]
    [InlineData("A", "vai-tro")]
    [InlineData("***", "vai-tro")]
    [InlineData("   ", "")]
    public void TheCode_IsMadeFromTheNameWithoutAccents(string name, string code)
        => Assert.Equal(code, RoleSlug.From(name));

    [Fact]
    public void ALongOrTakenCode_StaysWithinTheServersLimit_AndTakesTheNextNumber()
    {
        string code = RoleSlug.From(new string('a', 80));

        Assert.True((code + "-99").Length <= RoleDraft.MaxSlugLength);
        Assert.Equal("kho-3", RoleSlug.Free("Kho", ["kho", "KHO-2"]));
        Assert.Equal("kho", RoleSlug.Free("Kho", ["kho-2"]));
    }

    [Fact]
    public async Task ACodeTakenWhileSaving_IsTriedOnceMoreUnderTheNextFreeOne()
    {
        IRoleSocketClient roles = Roles();
        _ = roles.UpsertOrganizationRoleAsync(default!, default!, default, default!, default!, default)
            .ReturnsForAnyArgs(Task.FromResult((OpStatus.Stale, Guid.Empty)), Task.FromResult((OpStatus.Ok, Guid.CreateVersion7())));
        RolesScreen screen = await LoadAsync("owner", roles);
        screen.OpenCreate();
        screen.SetName("Kho");
        _ = roles.ListOrganizationRolesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (OrganizationRoleDefinitionWire[])[.. s_roles, Role("kho", 10, system: false)])));

        Assert.True(await screen.SaveAsync());

        _ = await roles.Received(1).UpsertOrganizationRoleAsync(
            "kho-2", "Kho", Arg.Any<short>(), Arg.Any<string[]>(), Arg.Any<string[]>(), 0, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ACodeRefusedTwice_ShowsTheFieldAndSaysSo()
    {
        IRoleSocketClient roles = Roles();
        AnswerUpsert(roles, OpStatus.Stale);
        RolesScreen screen = await LoadAsync("owner", roles);
        screen.OpenCreate();
        screen.SetName("Kho");

        Assert.False(await screen.SaveAsync());

        Assert.Equal("Roles_Error_SlugTaken", screen.EditorErrorKey);
        Assert.True(screen.Draft!.ShowsCode);
        _ = await roles.ReceivedWithAnyArgs(2).UpsertOrganizationRoleAsync(default!, default!, default, default!, default!, default);
    }

    [Fact]
    public async Task TheCodeOfAPresentRole_NeverFollowsItsName()
    {
        RolesScreen screen = await LoadAsync("owner", Roles());
        screen.OpenEdit(screen.Role("lead")!);

        screen.SetName("Khác hẳn");

        Assert.Equal("lead", screen.Draft!.Slug);
    }

    [Fact]
    public async Task ManageableRoles_AreThoseRankedBelowAndHoldingNothingMore_AndNoneWithoutTheAnswer()
    {
        RolesScreen screen = await LoadAsync("owner", Roles());
        screen.OpenCreate();
        screen.Draft!.Permissions.UnionWith([AdminPermissions.MemberUpdate, "chat.message.post"]);
        Assert.Empty(screen.ManageableRoles());

        screen.SetManagesAccounts(true);

        Assert.Equal(["clerk"], screen.ManageableRoles().Select(static r => r.Slug));
    }

    [Fact]
    public async Task ADraft_IsChanged_OnlyAfterSomethingWasChanged()
    {
        RolesScreen screen = await LoadAsync("owner", Roles());

        screen.OpenCopy(screen.Role("clerk")!);
        Assert.False(screen.IsDraftChanged);
        screen.SetName("Kho");
        Assert.True(screen.IsDraftChanged);

        screen.OpenEdit(screen.Role("lead")!);
        Assert.False(screen.IsDraftChanged);
        _ = screen.Draft!.Permissions.Remove("chat.message.post");
        Assert.True(screen.IsDraftChanged);
    }

    private static void AnswerUpsert(IRoleSocketClient client, OpStatus status)
        => _ = client.UpsertOrganizationRoleAsync(default!, default!, default, default!, default!, default)
            .ReturnsForAnyArgs(Task.FromResult((status, Guid.Empty)));

    private static IRoleSocketClient Roles()
    {
        IRoleSocketClient client = Substitute.For<IRoleSocketClient>();
        _ = client.ListOrganizationRolesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, s_roles)));
        return client;
    }

    private static async Task<RolesScreen> LoadAsync(string own, IRoleSocketClient roles)
    {
        IMemberSocketClient members = Substitute.For<IMemberSocketClient>();
        _ = members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<AdminMemberSnapshot>)
                [new(s_self, "Member", "member@example.test", MemberStatus.Active, false, [RoleGrantWire.Permanent(own)], 0, 0, 0)])));

        // The standing owner holds every node; anybody else what an administrator holds here.
        PermissionSet held = new(own == "owner" ? [.. PermissionCatalog.All.Select(static p => p.Node)] : s_held);
        RolesScreen screen = new(() => roles, held.Has, () => members, static () => s_self);
        await screen.LoadAsync().ConfigureAwait(false);
        return screen;
    }

    private static OrganizationRoleDefinitionWire Role(string slug, short priority, bool system, params string[] permissions)
        => new() { Slug = slug, DisplayName = slug, Priority = priority, IsSystem = system, Permissions = permissions };
}
