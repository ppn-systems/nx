// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.Access;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Access;

/// <summary>Member counts, comparison, copy and the guarded editor of the roles page.</summary>
public sealed class RoleInsightTests
{
    private static readonly Guid s_self = Guid.CreateVersion7();

    private static readonly OrganizationRoleDefinitionWire[] s_roles =
    [
        Role("owner", 255, system: true, "*", "compliance.erase"),
        Role("base", 10, system: false, "chat.message.post"),
        Role("lead", 50, system: false, ["base"], "compliance.oversee.read", "organization.role.manage"),
        Role("peer", 210, system: false, "chat.message.pin"),
    ];

    private static readonly string[] s_admin =
    [
        AdminPermissions.MemberRead, AdminPermissions.MemberUpdate, AdminPermissions.RoleRead, AdminPermissions.RoleManage,
        "chat.message.post",
    ];

    [Fact]
    public async Task Counts_AreReadOnceAndLeaveErasedMembersOut()
    {
        IMemberSocketClient members = Members(
            Member(s_self, "peer"), Member(Guid.CreateVersion7(), "base"), Member(Guid.CreateVersion7(), "lead"),
            Member(Guid.CreateVersion7(), "base") with { Status = MemberStatus.Disabled, DisplayName = "", Email = "" });
        RolesScreen screen = await LoadAsync(members, s_admin);

        Assert.True(screen.HasMemberCounts);
        Assert.Equal(1, screen.MemberCount("base"));
        Assert.Equal(1, screen.MemberCount("lead"));
        Assert.Equal(0, screen.MemberCount("owner"));
        _ = await members.Received(1).ListMembersForAdminAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(AdminPermissions.MemberRead)]
    [InlineData(AdminPermissions.MemberUpdate)]
    public async Task Counts_WithoutTheRightToReadTheList_AreNotAskedFor(string missing)
    {
        IMemberSocketClient members = Members(Member(s_self, "peer"));
        RolesScreen screen = await LoadAsync(members, [.. s_admin.Where(p => p != missing)]);

        Assert.False(screen.HasMemberCounts);
        Assert.Null(screen.MemberCount("peer"));
        Assert.Null(screen.CountErrorKey);
        Assert.Empty(members.ReceivedCalls());
    }

    [Fact]
    public async Task Counts_Refused_AreHiddenWithoutAnError()
    {
        IMemberSocketClient members = Substitute.For<IMemberSocketClient>();
        _ = members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Forbidden, (IReadOnlyList<AdminMemberSnapshot>)[])));
        RolesScreen screen = await LoadAsync(members, s_admin);

        Assert.False(screen.HasMemberCounts);
        Assert.Null(screen.CountErrorKey);
        Assert.Equal(4, screen.Roles.Count);
    }

    [Fact]
    public async Task Counts_Failed_KeepTheRolesAndARetryReadsThem()
    {
        IMemberSocketClient members = Substitute.For<IMemberSocketClient>();
        _ = members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("down"));
        RolesScreen screen = await LoadAsync(members, s_admin);

        Assert.Equal(ScreenErrors.Network, screen.CountErrorKey);
        Assert.Null(screen.ListErrorKey);
        Assert.Equal(4, screen.Roles.Count);
        Assert.False(screen.IsLoading);

        _ = members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<AdminMemberSnapshot>)[Member(s_self, "base")])));
        await screen.LoadAsync();

        Assert.Null(screen.CountErrorKey);
        Assert.Equal(1, screen.MemberCount("base"));
    }

    [Fact]
    public async Task Rank_HidesEditAndDeleteAndSaysWhy()
    {
        RolesScreen screen = await LoadAsync(Members(Member(s_self, "peer")), s_admin);
        OrganizationRoleDefinitionWire lead = screen.Roles[2];
        OrganizationRoleDefinitionWire peer = screen.Roles[3];

        Assert.Equal((short)210, screen.Authority.Priority);
        Assert.False(screen.CanEdit(peer));
        Assert.Equal("Roles_Locked_Priority", screen.LockedReasonKey(peer));
        Assert.True(screen.CanEdit(lead));
        Assert.False(screen.CanDelete(lead));
        Assert.Equal("Roles_Locked_Permissions", screen.LockedReasonKey(lead));
        Assert.True(screen.CanDelete(screen.Roles[1]));
        Assert.Null(screen.LockedReasonKey(screen.Roles[0]));
    }

    [Fact]
    public async Task Owner_MayGrantAnything()
    {
        RolesScreen screen = await LoadAsync(Members(Member(s_self, "owner")), s_admin);
        screen.OpenCreate();

        Assert.True(screen.Authority.IsStandingOwner);
        Assert.True(screen.CanToggle("compliance.erase"));
        Assert.True(screen.CanToggle("*"));
        Assert.True(screen.CanEdit(screen.Roles[3]));
    }

    [Fact]
    public async Task WithoutRoleManage_NothingCanBeChanged()
    {
        RolesScreen screen = await LoadAsync(Members(Member(s_self, "peer")), [.. s_admin.Where(static p => p != AdminPermissions.RoleManage)]);

        Assert.False(screen.CanManage);
        Assert.All(screen.Roles, r => Assert.False(screen.CanEdit(r) || screen.CanDelete(r) || screen.LockedReasonKey(r) is not null));
    }

    [Fact]
    public async Task ASystemRole_IsFoundForReading_AndOffersNoChange()
    {
        RolesScreen screen = await LoadAsync(Members(Member(s_self, "peer")), s_admin);

        OrganizationRoleDefinitionWire owner = screen.Role("owner")!;

        Assert.False(screen.CanEdit(owner));
        Assert.Null(screen.Role("gone"));
        Assert.Null(screen.Draft);
    }

    [Fact]
    public async Task Comparison_OpensWithAtMostThreeRoles_AndNotTheOwner()
    {
        RolesScreen screen = await LoadAsync(Members(), s_admin);

        Assert.Equal(["base", "lead", "peer"], screen.Comparison.Columns.Select(static r => r.Slug));
        Assert.False(screen.Comparison.IsShown("owner"));

        screen.Comparison.Show("owner", true);

        Assert.Equal(4, screen.Comparison.Columns.Count);
    }

    [Fact]
    public async Task TheList_IsNarrowedByKindAndByAnyWordOfTheRole_AndTheFiltersCanBeTakenAway()
    {
        RolesScreen screen = await LoadAsync(Members(), s_admin);
        static string Describe(OrganizationRoleDefinitionWire role) => role.DisplayName + (role.Slug == "lead" ? " Quản lý nhóm" : string.Empty);

        screen.Search = "quan ly";
        Assert.Equal(["lead"], screen.Listed(Describe).Select(static r => r.Slug));

        screen.Search = string.Empty;
        screen.BuiltInOnly = true;
        Assert.Equal(["owner"], screen.Listed(Describe).Select(static r => r.Slug));

        screen.ClearFilters();
        Assert.False(screen.IsFiltered);
        Assert.Equal(4, screen.Listed(Describe).Count);
    }

    [Fact]
    public async Task Comparison_TellsInheritedFromOwnAndCanShowOnlyDifferences()
    {
        RolesScreen screen = await LoadAsync(Members(), s_admin);
        RoleComparison comparison = screen.Comparison;
        comparison.Show("owner", false);
        comparison.Show("peer", false);

        ComparisonRow[] all = [.. comparison.Rows().SelectMany(static g => g.Rows)];
        Assert.Equal(["base", "lead"], comparison.Columns.Select(static r => r.Slug));
        Assert.Equal(PermissionCatalog.All.Count, all.Length);
        Assert.Equal([ComparisonCell.Own, ComparisonCell.Inherited], all.Single(static r => r.Node == "chat.message.post").Cells);
        Assert.Equal([ComparisonCell.None, ComparisonCell.Own], all.Single(static r => r.Node == "organization.role.manage").Cells);

        comparison.OnlyDifferences = true;
        Assert.Equal(
            ["organization.role.manage", "chat.message.post", "compliance.oversee.read"],
            comparison.Rows().SelectMany(static g => g.Rows).Select(static r => r.Node));

        comparison.Show("base", false);
        Assert.Empty(comparison.Rows());
    }

    [Fact]
    public async Task Copy_TakesWhatMayBeGrantedAndSaysWhatWasLeftOut()
    {
        IRoleSocketClient roles = Roles();
        RolesScreen screen = await LoadAsync(Members(Member(s_self, "peer")), s_admin, roles);

        screen.OpenCopy(screen.Roles[2]);
        RoleDraft draft = screen.Draft!;

        Assert.True(draft.IsCopy);
        Assert.False(draft.IsEdit);
        Assert.Equal(string.Empty, draft.Slug);
        Assert.Equal(string.Empty, draft.DisplayName);
        Assert.Equal((short)10, draft.Priority);
        Assert.Empty(draft.Inherits);
        Assert.Equal(["chat.message.post", "organization.role.manage"], draft.Permissions.Order(StringComparer.Ordinal));
        Assert.Equal(["compliance.oversee.read"], draft.Omitted.Where(static o => o.ReasonKey == "Roles_Omitted_Explicit").Select(static o => o.Node));

        Assert.False(await screen.ReviewAsync());
        Assert.Equal("Roles_Error_Name", screen.EditorErrorKey);
        Assert.False(await screen.SaveAsync());
        Assert.DoesNotContain(roles.ReceivedCalls(), static c => c.GetMethodInfo().Name == nameof(IRoleSocketClient.UpsertOrganizationRoleAsync));
    }

    [Fact]
    public async Task Copy_LeavesOutWhatTheMemberDoesNotHold_AndTakesNoRankOfTheSource()
    {
        RolesScreen screen = await LoadAsync(Members(Member(s_self, "peer")), [.. s_admin.Where(static p => p != "chat.message.post")]);

        screen.OpenCopy(screen.Roles[3]);

        Assert.Equal((short)10, screen.Draft!.Priority);
        Assert.Empty(screen.Draft.Permissions);
        Assert.Equal(
            [new OmittedGrant("chat.message.pin", "Roles_Omitted_NotHeld")],
            screen.Draft.Omitted);
    }

    [Fact]
    public async Task NewRole_UnderATakenCode_IsNotSent()
    {
        RolesScreen screen = await LoadAsync(Members(), s_admin);
        screen.OpenCreate();
        screen.Draft!.Slug = "Base";
        screen.Draft.DisplayName = "Again";

        Assert.False(await screen.ReviewAsync());
        Assert.Equal("Roles_Error_SlugTaken", screen.EditorErrorKey);
        Assert.Equal(FormField.Slug, screen.EditorFieldInError);
    }

    [Fact]
    public async Task Search_IgnoresAccentsAndCase()
    {
        RolesScreen screen = await LoadAsync(Members(), s_admin);
        screen.OpenCreate();
        screen.Draft!.Search = "GIAM sat";

        IReadOnlyList<PermissionGroup> groups = screen.EditorGroups(static n => n == "compliance.oversee.read" ? "Xem kênh để giám sát" : "khác");

        Assert.Equal(["compliance.oversee.read"], Assert.Single(groups).Nodes);
    }

    [Fact]
    public async Task GroupBox_NeverTicksExplicitOnlyOrUnheldPermissions()
    {
        RolesScreen screen = await LoadAsync(
            Members(Member(s_self, "peer")),
            [.. s_admin, "compliance.audit.read", "compliance.erase", "compliance.oversee.read"]);
        screen.OpenCreate();
        PermissionGroup compliance = screen.EditorCatalog.Single(static g => g.Key == "compliance");

        screen.SetGroup(compliance, true);

        Assert.Equal(["compliance.audit.read"], screen.Draft!.Permissions);
        Assert.False(screen.CanToggle("compliance.export"));
        Assert.Equal("Roles_Blocked_NotHeld", screen.BlockedReasonKey("compliance.export"));
        Assert.True(screen.CanToggle("compliance.oversee.read"));

        _ = screen.Draft.Permissions.Add("compliance.export");
        Assert.True(screen.CanToggle("compliance.export"));
        screen.SetGroup(compliance, false);
        Assert.Empty(screen.Draft.Permissions);
    }

    [Fact]
    public async Task Inherits_OffersNeitherAnUnheldRoleNorADependent()
    {
        RolesScreen screen = await LoadAsync(Members(Member(s_self, "peer")), s_admin);
        screen.OpenEdit(screen.Roles[1]);

        Assert.False(screen.CanToggleInherit(screen.Roles[2]));
        Assert.False(screen.CanToggleInherit(screen.Roles[3]));
    }

    [Fact]
    public async Task Summary_ListsChangesAndCountsHoldersOfDependentRolesBeforeSaving()
    {
        IRoleSocketClient roles = Roles();
        RolesScreen screen = await LoadAsync(
            Members(Member(s_self, "owner"), Member(Guid.CreateVersion7(), "base"), Member(Guid.CreateVersion7(), "lead", "base")),
            s_admin, roles);
        screen.OpenEdit(screen.Roles[1]);
        _ = screen.Draft!.Permissions.Remove("chat.message.post");
        _ = screen.Draft.Permissions.Add("chat.message.pin");

        Assert.True(await screen.ReviewAsync());
        RoleChanges changes = screen.Changes();

        Assert.Equal(["chat.message.pin"], changes.Added);
        Assert.Equal(["chat.message.post"], changes.Removed);
        Assert.Equal(2, changes.AffectedMembers);
        Assert.DoesNotContain(roles.ReceivedCalls(), static c => c.GetMethodInfo().Name == nameof(IRoleSocketClient.UpsertOrganizationRoleAsync));
        screen.BackToForm();
        Assert.False(screen.Draft.IsReviewing);
    }

    [Fact]
    public async Task Summary_WithoutTheMemberList_SaysTheCountIsUnknown()
    {
        RolesScreen screen = await LoadAsync(Members(), [.. s_admin.Where(static p => p != AdminPermissions.MemberRead)]);
        screen.OpenEdit(screen.Roles[1]);

        Assert.Null(screen.Changes().AffectedMembers);
    }

    [Theory]
    [InlineData(OpStatus.Forbidden, "Roles_Error_Forbidden")]
    [InlineData(OpStatus.RateLimited, "Error_RateLimited")]
    public async Task Save_Refused_KeepsTheEditorAndExplains(OpStatus status, string key)
    {
        IRoleSocketClient roles = Roles();
        _ = roles.UpsertOrganizationRoleAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<short>(), Arg.Any<string[]>(), Arg.Any<string[]>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((status, Guid.Empty)));
        RolesScreen screen = await LoadAsync(Members(), s_admin, roles);
        screen.OpenEdit(screen.Roles[1]);

        Assert.False(await screen.SaveAsync());

        Assert.Equal(key, screen.EditorErrorKey);
        Assert.NotNull(screen.Draft);
    }

    [Theory]
    [InlineData(OpStatus.Forbidden, "Roles_Error_Forbidden")]
    [InlineData(OpStatus.Conflict, "Roles_Error_Inherited")]
    public async Task Delete_Refused_Explains(OpStatus status, string key)
    {
        IRoleSocketClient roles = Roles();
        _ = roles.DeleteOrganizationRoleAsync("base", Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(status));
        RolesScreen screen = await LoadAsync(Members(), s_admin, roles);
        screen.RequestDelete(screen.Roles[1]);

        Assert.False(await screen.ConfirmDeleteAsync());

        Assert.Equal(key, screen.DeleteErrorKey);
    }

    [Fact]
    public async Task ReloadAfterAReconnect_KeepsTheDraftAndAsksOnceEach()
    {
        IRoleSocketClient? roles = Roles();
        IMemberSocketClient? members = Members(Member(s_self, "peer"));
        RolesScreen screen = new(() => roles, static _ => true, () => members, static () => s_self);
        await screen.LoadAsync();
        screen.OpenCopy(screen.Roles[1]);
        screen.Draft!.DisplayName = "Typed";
        roles = Roles();
        members = Members(Member(s_self, "peer"), Member(Guid.CreateVersion7(), "base"));

        await screen.LoadAsync();

        Assert.Equal("Typed", screen.Draft.DisplayName);
        Assert.Equal(1, screen.MemberCount("base"));
        _ = Assert.Single(roles.ReceivedCalls());
        _ = Assert.Single(members.ReceivedCalls());
    }

    [Fact]
    public async Task RoleChangedElsewhere_IsRefusedAtTheReview()
    {
        IRoleSocketClient roles = Roles();
        RolesScreen screen = await LoadAsync(Members(), s_admin, roles);
        screen.OpenEdit(screen.Roles[1]);
        screen.Draft!.DisplayName = "Renamed";
        Answer(roles, OpStatus.Ok, Revised(s_roles[1], 7));

        Assert.False(await screen.ReviewAsync());

        Assert.Equal("Roles_Error_Changed", screen.EditorErrorKey);
        Assert.True(screen.EditorNeedsLoad);
        Assert.False(screen.Draft.IsReviewing);
        Assert.Equal("Renamed", screen.Draft.DisplayName);
        AssertNothingSent(roles);
    }

    [Fact]
    public async Task RoleDeletedElsewhere_IsRefusedAtTheReview()
    {
        IRoleSocketClient roles = Roles();
        RolesScreen screen = await LoadAsync(Members(), s_admin, roles);
        screen.OpenEdit(screen.Roles[1]);
        Answer(roles, OpStatus.Ok, s_roles[0]);

        Assert.False(await screen.ReviewAsync());

        Assert.Equal("Roles_Error_Gone", screen.EditorErrorKey);
        Assert.True(screen.EditorNeedsLoad);
        AssertNothingSent(roles);
    }

    [Fact]
    public async Task NewCodeTakenElsewhere_IsRefusedAtTheReview()
    {
        IRoleSocketClient roles = Roles();
        RolesScreen screen = await LoadAsync(Members(), s_admin, roles);
        screen.OpenCreate();
        screen.Draft!.Slug = "taken";
        screen.Draft.DisplayName = "Mine";
        Answer(roles, OpStatus.Ok, [.. s_roles, Role("taken", 10, system: false)]);

        Assert.False(await screen.ReviewAsync());

        Assert.Equal("Roles_Error_SlugTaken", screen.EditorErrorKey);
        Assert.Equal(FormField.Slug, screen.EditorFieldInError);
        AssertNothingSent(roles);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReloadFailed_AtTheReview_SendsNothing(bool throws)
    {
        IRoleSocketClient roles = Roles();
        RolesScreen screen = await LoadAsync(Members(), s_admin, roles);
        screen.OpenEdit(screen.Roles[1]);
        if (throws)
        {
            _ = roles.ListOrganizationRolesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new IOException("down"));
        }
        else
        {
            Answer(roles, OpStatus.Unavailable);
        }

        Assert.False(await screen.ReviewAsync());

        Assert.Equal("Roles_Error_Reload", screen.EditorErrorKey);
        Assert.False(screen.IsBusy);
        AssertNothingSent(roles);
    }

    [Theory]
    [InlineData(OpStatus.Stale, "Roles_Error_Changed")]
    [InlineData(OpStatus.NotFound, "Roles_Error_Gone")]
    public async Task SaveRefusedByTheServer_KeepsWhatWasTyped_AndSendsTheRevisionItOpened(OpStatus answer, string errorKey)
    {
        IRoleSocketClient roles = Roles();
        Answer(roles, OpStatus.Ok, s_roles[0], Revised(s_roles[1], 3));
        AnswerUpsert(roles, answer);
        RolesScreen screen = await LoadAsync(Members(), s_admin, roles);
        screen.OpenEdit(screen.Roles[1]);
        screen.Draft!.DisplayName = "Renamed";
        Assert.True(await screen.ReviewAsync());

        Assert.False(await screen.SaveAsync());

        Assert.Equal(errorKey, screen.EditorErrorKey);
        Assert.True(screen.EditorNeedsLoad);
        Assert.False(screen.Draft.IsReviewing);
        Assert.Equal("Renamed", screen.Draft.DisplayName);
        _ = await roles.Received(1).UpsertOrganizationRoleAsync(
            "base", "Renamed", Arg.Any<short>(), Arg.Any<string[]>(), Arg.Any<string[]>(), 3, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CreateRefusedByTheServer_SaysTheCodeIsTaken_AndKeepsTheForm()
    {
        IRoleSocketClient roles = Roles();
        AnswerUpsert(roles, OpStatus.Stale);
        RolesScreen screen = await LoadAsync(Members(), s_admin, roles);
        screen.OpenCreate();
        screen.Draft!.Slug = "taken";
        screen.Draft.DisplayName = "Mine";

        Assert.False(await screen.SaveAsync());

        Assert.Equal("Roles_Error_SlugTaken", screen.EditorErrorKey);
        Assert.Equal(FormField.Slug, screen.EditorFieldInError);
        Assert.Equal("Mine", screen.Draft.DisplayName);
        Assert.Equal("taken", screen.Draft.Slug);
        _ = await roles.Received(1).UpsertOrganizationRoleAsync(
            "taken", "Mine", Arg.Any<short>(), Arg.Any<string[]>(), Arg.Any<string[]>(), 0, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LoadPresent_AfterARefusal_OpensTheStoredRole_AndSendsNothing()
    {
        IRoleSocketClient roles = Roles();
        AnswerUpsert(roles, OpStatus.Stale);
        RolesScreen screen = await LoadAsync(Members(), s_admin, roles);
        screen.OpenEdit(screen.Roles[1]);
        screen.Draft!.DisplayName = "Mine";
        Assert.False(await screen.SaveAsync());
        Answer(roles, OpStatus.Ok, s_roles[0], Revised(s_roles[1], 9));

        await screen.LoadPresentAsync();

        Assert.Equal("base", screen.Draft!.DisplayName);
        Assert.Equal(9, screen.Draft.Original!.Revision);
        Assert.Null(screen.EditorErrorKey);
        Assert.False(screen.EditorNeedsLoad);
        _ = Assert.Single(roles.ReceivedCalls(), static c => c.GetMethodInfo().Name == nameof(IRoleSocketClient.UpsertOrganizationRoleAsync));
    }

    [Theory]
    [InlineData(OpStatus.Stale, "Roles_Error_Changed")]
    [InlineData(OpStatus.NotFound, "Roles_Error_Gone")]
    public async Task DeleteRefusedByTheServer_KeepsTheQuestion_UntilThePresentRoleIsLoaded(OpStatus answer, string errorKey)
    {
        IRoleSocketClient roles = Roles();
        _ = roles.DeleteOrganizationRoleAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(answer));
        RolesScreen screen = await LoadAsync(Members(), s_admin, roles);
        screen.RequestDelete(screen.Roles[1]);

        Assert.False(await screen.ConfirmDeleteAsync());

        Assert.Equal(errorKey, screen.DeleteErrorKey);
        Assert.True(screen.DeleteNeedsLoad);
        Assert.Equal("base", screen.PendingDeleteSlug);
        Answer(roles, OpStatus.Ok, s_roles[0], Revised(s_roles[1], 4));
        await screen.LoadPresentForDeleteAsync();
        Assert.False(screen.DeleteNeedsLoad);
        _ = await roles.Received(1).DeleteOrganizationRoleAsync(Arg.Any<string>(), Arg.Any<long>(), Arg.Any<CancellationToken>());

        _ = await screen.ConfirmDeleteAsync();

        _ = await roles.Received(1).DeleteOrganizationRoleAsync("base", 4, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UnchangedRole_IsSent()
    {
        IRoleSocketClient roles = Roles();
        _ = roles.UpsertOrganizationRoleAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<short>(), Arg.Any<string[]>(), Arg.Any<string[]>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, Guid.Empty)));
        RolesScreen screen = await LoadAsync(Members(), s_admin, roles);
        screen.OpenEdit(screen.Roles[1]);

        Assert.True(await screen.ReviewAsync());
        Assert.True(await screen.SaveAsync());
    }

    [Fact]
    public async Task Summary_ListsNamePriorityParentsAndSavedEntries()
    {
        RolesScreen screen = await LoadAsync(Members(), s_admin, Roles());
        screen.OpenEdit(screen.Roles[2]);
        screen.Draft!.DisplayName = "Chief";
        screen.Draft.Priority = 60;
        _ = screen.Draft.Inherits.Remove("base");
        _ = screen.Draft.Inherits.Add("peer");

        RoleChanges changes = screen.Changes();

        Assert.Equal("lead", changes.OldName);
        Assert.Equal((short)50, changes.OldPriority);
        Assert.Equal(["peer"], changes.AddedParents);
        Assert.Equal(["base"], changes.RemovedParents);
    }

    [Fact]
    public async Task Summary_WildcardReplacedByEveryNode_ShowsTheEntries()
    {
        IRoleSocketClient roles = Roles();
        Answer(roles, OpStatus.Ok, Role("chatty", 10, system: false, "chat.*"));
        RolesScreen screen = await LoadAsync(Members(), s_admin, roles);
        screen.OpenEdit(screen.Roles[0]);
        Assert.Equal("chat.*", screen.CoveredBy("chat.message.post"));
        _ = screen.Draft!.Permissions.Remove("chat.*");
        screen.Draft.Permissions.UnionWith(PermissionCatalog.Expand("chat.*"));

        RoleChanges changes = screen.Changes();

        Assert.Empty(changes.Added);
        Assert.Empty(changes.Removed);
        Assert.Equal(["chat.*"], changes.RemovedEntries);
        Assert.Equal(PermissionCatalog.Expand("chat.*").Order(StringComparer.Ordinal), changes.AddedEntries);
        Assert.Null(screen.CoveredBy("chat.message.post"));
    }

    [Theory]
    [InlineData("lead", false)]
    [InlineData("peer", true)]
    [InlineData("owner", true)]
    public async Task RoleCommands_NeedTheAdministratorRank(string ownRole, bool offered)
    {
        RolesScreen screen = await LoadAsync(Members(Member(s_self, ownRole)), s_admin);

        Assert.Equal(offered, screen.CanManage);
        Assert.Equal(!offered, screen.IsBelowAdminRank);
    }

    [Fact]
    public void Warnings_NameWhatTheRoleCannotUse()
    {
        string[] nodes = ["organization.member.create", "chat.message.post", "compliance.export", "compliance.erase"];

        Assert.True(RolesScreen.LacksUseOfApp(nodes));
        Assert.False(RolesScreen.LacksUseOfApp(RoleCompiler.Effective(["*"], [], []).Keys));
        Assert.Equal(["compliance.erase", "organization.member.create"], RolesScreen.RankBlocked(nodes, 199));
        Assert.Empty(RolesScreen.RankBlocked(nodes, 200));
    }

    [Fact]
    public void StandingOwner_IsReadFromTheRoles_AsThePermissionListNamesNodesOnly()
    {
        PermissionSet nodes = new(["chat.message.post"]);

        RoleAuthority owner = new(s_roles, ["owner"], nodes.Has);
        RoleAuthority peer = new(s_roles, ["peer"], nodes.Has);

        Assert.True(owner.IsStandingOwner);
        Assert.True(owner.CanActOn(["owner"]));
        Assert.False(peer.IsStandingOwner);
        Assert.False(peer.CanActOn(["peer"]));
        Assert.True(peer.CanActOn(["base"]));
    }

    private static void Answer(IRoleSocketClient client, OpStatus status, params OrganizationRoleDefinitionWire[] roles)
        => _ = client.ListOrganizationRolesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((status, roles)));

    private static OrganizationRoleDefinitionWire Revised(OrganizationRoleDefinitionWire role, long revision)
        => new()
        {
            Slug = role.Slug,
            DisplayName = role.DisplayName,
            Priority = role.Priority,
            IsSystem = role.IsSystem,
            Permissions = role.Permissions,
            Inherits = role.Inherits,
            Revision = revision,
        };

    private static void AnswerUpsert(IRoleSocketClient client, OpStatus status)
        => _ = client.UpsertOrganizationRoleAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<short>(), Arg.Any<string[]>(), Arg.Any<string[]>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((status, Guid.Empty)));

    private static void AssertNothingSent(IRoleSocketClient client)
        => Assert.DoesNotContain(client.ReceivedCalls(), static c => c.GetMethodInfo().Name == nameof(IRoleSocketClient.UpsertOrganizationRoleAsync));

    private static async Task<RolesScreen> LoadAsync(IMemberSocketClient members, string[] held, IRoleSocketClient? roles = null)
    {
        IRoleSocketClient client = roles ?? Roles();
        PermissionSet permissions = new(held);
        RolesScreen screen = new(() => client, permissions.Has, () => members, static () => s_self);
        await screen.LoadAsync().ConfigureAwait(false);
        return screen;
    }

    private static IRoleSocketClient Roles()
    {
        IRoleSocketClient client = Substitute.For<IRoleSocketClient>();
        _ = client.ListOrganizationRolesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, s_roles)));
        return client;
    }

    private static IMemberSocketClient Members(params AdminMemberSnapshot[] list)
    {
        IMemberSocketClient client = Substitute.For<IMemberSocketClient>();
        _ = client.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<AdminMemberSnapshot>)list)));
        return client;
    }

    private static AdminMemberSnapshot Member(Guid id, params string[] slugs)
        => new(id, "Member", "member@example.test", MemberStatus.Active, false, [.. slugs.Select(RoleGrantWire.Permanent)], 0, 0, 0);

    private static OrganizationRoleDefinitionWire Role(string slug, short priority, bool system, params string[] permissions)
        => Role(slug, priority, system, [], permissions);

    private static OrganizationRoleDefinitionWire Role(string slug, short priority, bool system, string[] inherits, params string[] permissions)
        => new() { Slug = slug, DisplayName = slug, Priority = priority, IsSystem = system, Permissions = permissions, Inherits = inherits };
}
