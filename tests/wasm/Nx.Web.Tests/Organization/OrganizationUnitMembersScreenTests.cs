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
using Nx.Contracts.Identity.Units;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Web.ViewModels.Screens.Organization;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Organization;

public sealed class OrganizationUnitMembersScreenTests
{
    private static AdminMemberSnapshot Member(Guid id, string name, MemberStatus status = MemberStatus.Active)
        => new(id, name, name.Replace(' ', '.') + "@x.test", status, false, [], 0, 0, 0);

    private static (OrganizationUnitMembersScreen Screen, IOrganizationUnitSocketClient Units, Guid A, Guid B, Guid C) Build(bool canManage = true)
    {
        Guid unitId = Guid.NewGuid();
        Guid a = Guid.NewGuid();
        Guid b = Guid.NewGuid();
        Guid c = Guid.NewGuid();
        IOrganizationUnitSocketClient units = Substitute.For<IOrganizationUnitSocketClient>();
        _ = units.ListOrganizationUnitMembersAsync(unitId, Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, new[] { a }));
        IMemberSocketClient identity = Substitute.For<IMemberSocketClient>();
        IReadOnlyList<AdminMemberSnapshot> dir = [Member(a, "Nguyễn An"), Member(b, "Bùi Bình"), Member(c, "Cao Cường", MemberStatus.Disabled)];
        _ = identity.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, dir));
        OrganizationUnitMembersScreen screen = new(unitId, () => units, () => identity, _ => canManage);
        return (screen, units, a, b, c);
    }

    private static OrganizationUnitWire Unit(Guid id, string name) => new() { UnitId = id, Name = name };

    private static Task<(OpStatus Status, OrganizationUnitWire[] Units)> UnitList(params OrganizationUnitWire[] units)
        => Task.FromResult((OpStatus.Ok, units));

    private static (OrganizationUnitMembersScreen Screen, IOrganizationUnitSocketClient Units, Guid UnitId) BuildNamed()
    {
        Guid unitId = Guid.NewGuid();
        IOrganizationUnitSocketClient units = Substitute.For<IOrganizationUnitSocketClient>();
        _ = units.ListOrganizationUnitMembersAsync(unitId, Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, Array.Empty<Guid>()));
        IMemberSocketClient identity = Substitute.For<IMemberSocketClient>();
        IReadOnlyList<AdminMemberSnapshot> dir = [Member(Guid.NewGuid(), "Bùi Bình")];
        _ = identity.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, dir));
        return (new OrganizationUnitMembersScreen(unitId, () => units, () => identity, _ => true), units, unitId);
    }

    [Fact]
    public async Task Load_NamesTheUnit_AndFollowsARename()
    {
        (OrganizationUnitMembersScreen screen, IOrganizationUnitSocketClient units, Guid unitId) = BuildNamed();
        _ = units.ListOrganizationUnitsAsync(Arg.Any<CancellationToken>()).Returns(
            _ => UnitList(Unit(Guid.NewGuid(), "Lớp khác"), Unit(unitId, "Lớp 10A")),
            _ => UnitList(Unit(unitId, "Lớp 11A")));

        await screen.LoadAsync();
        Assert.Equal("Lớp 10A", screen.UnitName);

        await screen.LoadAsync();
        Assert.Equal("Lớp 11A", screen.UnitName);
    }

    [Theory]
    [InlineData("refused")]
    [InlineData("failed")]
    [InlineData("absent")]
    public async Task Load_WithoutTheName_DropsTheOldOne_AndKeepsAWorkingPage(string answer)
    {
        (OrganizationUnitMembersScreen screen, IOrganizationUnitSocketClient units, Guid unitId) = BuildNamed();
        _ = units.ListOrganizationUnitsAsync(Arg.Any<CancellationToken>()).Returns(
            _ => UnitList(Unit(unitId, "Lớp 10A")),
            _ => answer switch
            {
                "refused" => Task.FromResult((OpStatus.Forbidden, Array.Empty<OrganizationUnitWire>())),
                "failed" => Task.FromException<(OpStatus, OrganizationUnitWire[])>(new TimeoutException()),
                _ => UnitList(Unit(Guid.NewGuid(), "Lớp khác")),
            });
        await screen.LoadAsync();

        await screen.LoadAsync();

        Assert.Null(screen.UnitName);
        Assert.Null(screen.ListErrorKey);
        _ = Assert.Single(screen.Candidates);
    }

    [Fact]
    public async Task Load_ShowsTheMembers_WhileTheNameIsOnItsWay()
    {
        (OrganizationUnitMembersScreen screen, IOrganizationUnitSocketClient units, Guid unitId) = BuildNamed();
        TaskCompletionSource<(OpStatus, OrganizationUnitWire[])> list = new();
        _ = units.ListOrganizationUnitsAsync(Arg.Any<CancellationToken>()).Returns(_ => list.Task);
        int settled = 0;
        screen.Changed += () => settled += screen is { IsLoading: false, Candidates.Count: 1, UnitName: null } ? 1 : 0;

        Task load = screen.LoadAsync();

        Assert.Equal(1, settled);
        list.SetResult((OpStatus.Ok, [Unit(unitId, "Lớp 10A")]));
        await load.ConfigureAwait(true);
        Assert.Equal("Lớp 10A", screen.UnitName);
    }

    [Fact]
    public async Task Load_LateAnswerOfAnOlderLoad_DoesNotReplaceTheNewerName()
    {
        (OrganizationUnitMembersScreen screen, IOrganizationUnitSocketClient units, Guid unitId) = BuildNamed();
        TaskCompletionSource<(OpStatus, OrganizationUnitWire[])> older = new();
        _ = units.ListOrganizationUnitsAsync(Arg.Any<CancellationToken>()).Returns(
            _ => older.Task,
            _ => UnitList(Unit(unitId, "Lớp 11A")));
        Task first = screen.LoadAsync();
        await screen.LoadAsync();

        older.SetResult((OpStatus.Ok, [Unit(unitId, "Lớp 10A")]));
        await first.ConfigureAwait(true);

        Assert.Equal("Lớp 11A", screen.UnitName);
    }

    [Fact]
    public async Task Load_SplitsAssignedAndCandidates_ExcludingDisabled()
    {
        (OrganizationUnitMembersScreen screen, _, Guid a, Guid b, _) = Build();

        await screen.LoadAsync();

        Assert.Equal([a], [.. screen.Assigned.Select(m => m.MemberId)]);
        Assert.Equal([b], [.. screen.Candidates.Select(m => m.MemberId)]);
        Assert.False(screen.IsDirty);
    }

    private static async Task<(OrganizationUnitMembersScreen Screen, Guid Do, Guid Duong, Guid Bui)> BuildOrderedAsync()
    {
        Guid unitId = Guid.NewGuid();
        Guid doId = Guid.NewGuid();
        Guid duong = Guid.NewGuid();
        Guid bui = Guid.NewGuid();
        IOrganizationUnitSocketClient units = Substitute.For<IOrganizationUnitSocketClient>();
        _ = units.ListOrganizationUnitMembersAsync(unitId, Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, Array.Empty<Guid>()));
        IMemberSocketClient identity = Substitute.For<IMemberSocketClient>();
        IReadOnlyList<AdminMemberSnapshot> dir = [Member(doId, "Đỗ Dũng"), Member(duong, "Dương An"), Member(bui, "Bùi Bình")];
        _ = identity.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, dir));
        OrganizationUnitMembersScreen screen = new(unitId, () => units, () => identity, _ => true);
        await screen.LoadAsync().ConfigureAwait(false);
        return (screen, doId, duong, bui);
    }

    [Fact]
    public async Task Query_Cleared_RestoresFullLists()
    {
        (OrganizationUnitMembersScreen screen, _, Guid a, Guid b, _) = Build();
        await screen.LoadAsync();

        screen.Query = "bui";
        screen.PickerQuery = "bui";
        Assert.Empty(screen.Assigned);
        screen.Query = string.Empty;
        screen.PickerQuery = string.Empty;

        Assert.Equal([a], [.. screen.Assigned.Select(m => m.MemberId)]);
        Assert.Equal([b], [.. screen.Candidates.Select(m => m.MemberId)]);
    }

    [Fact]
    public async Task Add_MovesRowFromCandidatesToAssigned_KeepingNameOrder()
    {
        (OrganizationUnitMembersScreen screen, Guid doId, Guid duong, Guid bui) = await BuildOrderedAsync();
        Assert.Equal([bui, doId, duong], [.. screen.Candidates.Select(m => m.MemberId)]);

        screen.Add(duong);
        screen.Add(bui);

        Assert.Equal([bui, duong], [.. screen.Assigned.Select(m => m.MemberId)]);
        Assert.Equal([doId], [.. screen.Candidates.Select(m => m.MemberId)]);
    }

    [Fact]
    public async Task AssignedAndCandidates_ReturnSameInstanceUntilStateChanges()
    {
        (OrganizationUnitMembersScreen screen, _, Guid a, _, _) = Build();
        await screen.LoadAsync();

        Assert.Same(screen.Assigned, screen.Assigned);
        Assert.Same(screen.Candidates, screen.Candidates);
        IReadOnlyList<MemberRow> assigned = screen.Assigned;
        IReadOnlyList<MemberRow> candidates = screen.Candidates;
        screen.Remove(a);

        Assert.NotSame(assigned, screen.Assigned);
        Assert.NotSame(candidates, screen.Candidates);
    }

    [Fact]
    public async Task Search_IsUnaccented()
    {
        (OrganizationUnitMembersScreen screen, _, _, Guid b, _) = Build();
        await screen.LoadAsync();

        screen.Query = "bui binh";
        screen.PickerQuery = "bui binh";

        Assert.Equal([b], [.. screen.Candidates.Select(m => m.MemberId)]);
        Assert.Empty(screen.Assigned);
    }

    [Fact]
    public async Task Save_DisabledUntilChanged_ThenSendsOnlyTheChanges_AndLoadsTheUnitAgain()
    {
        (OrganizationUnitMembersScreen screen, IOrganizationUnitSocketClient units, Guid a, Guid b, _) = Build();
        _ = units.ChangeOrganizationUnitMembersAsync(Arg.Any<Guid>(), Arg.Any<Guid[]>(), Arg.Any<Guid[]>(), Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, 1, 0));
        await screen.LoadAsync();
        Assert.False(await screen.SaveAsync());

        screen.Add(b);
        Assert.True(screen.IsDirty);
        // Another administrator removed A while this page was open.
        _ = units.ListOrganizationUnitMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, new[] { b }));
        Assert.True(await screen.SaveAsync());

        _ = await units.Received(1).ChangeOrganizationUnitMembersAsync(
            Arg.Any<Guid>(),
            Arg.Is<Guid[]>(ids => ids.Length == 1 && ids[0] == b),
            Arg.Is<Guid[]>(ids => ids.Length == 0),
            Arg.Any<CancellationToken>());
        Assert.Equal((1, 0), screen.LastResult);
        Assert.False(screen.IsDirty);
        Assert.Equal([b], [.. screen.Assigned.Select(m => m.MemberId)]);
        Assert.Contains(a, screen.Candidates.Select(m => m.MemberId));
    }

    [Fact]
    public async Task Save_AfterARemoval_SendsOnlyWhoWasRemoved()
    {
        (OrganizationUnitMembersScreen screen, IOrganizationUnitSocketClient units, Guid a, _, _) = Build();
        _ = units.ChangeOrganizationUnitMembersAsync(Arg.Any<Guid>(), Arg.Any<Guid[]>(), Arg.Any<Guid[]>(), Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, 0, 1));
        await screen.LoadAsync();

        screen.Remove(a);
        Assert.True(await screen.SaveAsync());

        _ = await units.Received(1).ChangeOrganizationUnitMembersAsync(
            Arg.Any<Guid>(),
            Arg.Is<Guid[]>(ids => ids.Length == 0),
            Arg.Is<Guid[]>(ids => ids.Length == 1 && ids[0] == a),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AddAndRemove_WhileSaving_AreIgnored()
    {
        (OrganizationUnitMembersScreen screen, IOrganizationUnitSocketClient units, Guid a, Guid b, _) = Build();
        TaskCompletionSource<(OpStatus, int, int)> answer = new();
        _ = units.ChangeOrganizationUnitMembersAsync(Arg.Any<Guid>(), Arg.Any<Guid[]>(), Arg.Any<Guid[]>(), Arg.Any<CancellationToken>()).Returns(_ => answer.Task);
        await screen.LoadAsync();
        screen.Add(b);
        screen.Remove(a);
        Task<bool> save = screen.SaveAsync();

        screen.Add(a);
        screen.Remove(b);

        Assert.Equal([b], [.. screen.Assigned.Select(m => m.MemberId)]);
        answer.SetResult((OpStatus.Ok, 1, 0));
        Assert.True(await save.ConfigureAwait(true));
    }

    [Fact]
    public async Task Save_MoreChangesThanOneCommandCarries_IsBlocked()
    {
        Guid[] stored = [.. Enumerable.Range(0, 2501).Select(_ => Guid.NewGuid())];
        IOrganizationUnitSocketClient units = Substitute.For<IOrganizationUnitSocketClient>();
        _ = units.ListOrganizationUnitMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, stored));
        IMemberSocketClient identity = Directory(OpStatus.Ok, []);
        using OrganizationUnitMembersScreen screen = new(Guid.NewGuid(), () => units, () => identity, _ => true);
        await screen.LoadAsync();

        foreach (Guid id in stored)
        {
            screen.Remove(id);
        }

        for (int i = 0; i < 2499; i++)
        {
            screen.Add(Guid.NewGuid());
        }

        Assert.False(screen.HasTooManyChanges);
        Assert.True(screen.CanSave);
        screen.Add(Guid.NewGuid());
        Assert.True(screen.HasTooManyChanges);
        Assert.False(screen.CanSave);
        Assert.False(await screen.SaveAsync());
    }

    private static IMemberSocketClient Directory(OpStatus status, IReadOnlyList<AdminMemberSnapshot> members)
    {
        IMemberSocketClient identity = Substitute.For<IMemberSocketClient>();
        _ = identity.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns((status, members));
        return identity;
    }

    private static OrganizationMemberSnapshot Found(Guid id, string name) => new(id, name, name.Replace(' ', '.') + "@x.test");

    private static MemberProfileSnapshot Profile(Guid id, string name)
        => new(id, name, string.Empty, string.Empty, string.Empty, default, 0, 0, 0, Guid.Empty, Guid.Empty);

    private static IMemberSocketClient WithoutAdminList(IReadOnlyList<OrganizationMemberSnapshot> found, Func<Guid, (OpStatus, MemberProfileSnapshot?)> profile)
    {
        IMemberSocketClient identity = Substitute.For<IMemberSocketClient>();
        _ = identity.SearchOrganizationMembersAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new MemberSearchSnapshot(OpStatus.Ok, found, false, string.Empty, Guid.Empty));
        _ = identity.GetMemberProfileAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call => profile(call.Arg<Guid>()));
        return identity;
    }

    private static (OrganizationUnitMembersScreen Screen, IOrganizationUnitSocketClient Units) Limited(
        Guid[] assigned, IMemberSocketClient identity, params string[] nodes)
    {
        IOrganizationUnitSocketClient units = Substitute.For<IOrganizationUnitSocketClient>();
        _ = units.ListOrganizationUnitMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, assigned));
        _ = units.ChangeOrganizationUnitMembersAsync(Arg.Any<Guid>(), Arg.Any<Guid[]>(), Arg.Any<Guid[]>(), Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, 0, 1));
        return (new OrganizationUnitMembersScreen(Guid.NewGuid(), () => units, () => identity, nodes.Contains), units);
    }

    [Fact]
    public async Task UnitManageAlone_Loads_KeepsMembersWithoutAName_AndSavesOnlyTheRemoval()
    {
        Guid named = Guid.NewGuid();
        Guid nameless = Guid.NewGuid();
        Guid other = Guid.NewGuid();
        IMemberSocketClient identity = WithoutAdminList([], id => id == nameless ? (OpStatus.NotFound, null) : (OpStatus.Ok, Profile(id, id == named ? "Bùi Bình" : "An")));
        (OrganizationUnitMembersScreen screen, IOrganizationUnitSocketClient units) = Limited([named, nameless, other], identity, AdminPermissions.UnitManage);

        await screen.LoadAsync();

        Assert.Null(screen.ListErrorKey);
        Assert.Equal([other, named, nameless], [.. screen.Assigned.Select(m => m.MemberId)]);
        Assert.Equal(string.Empty, screen.Assigned[2].DisplayName);
        Assert.False(screen.CanSearch);
        Assert.False(screen.HasUnreadNames);
        screen.Remove(named);
        Assert.True(await screen.SaveAsync());
        _ = await units.Received(1).ChangeOrganizationUnitMembersAsync(
            Arg.Any<Guid>(), Arg.Is<Guid[]>(ids => ids.Length == 0), Arg.Is<Guid[]>(ids => ids.Length == 1 && ids[0] == named), Arg.Any<CancellationToken>());
        _ = await identity.DidNotReceive().ListMembersForAdminAsync(Arg.Any<CancellationToken>());
        _ = await identity.DidNotReceive().SearchOrganizationMembersAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UnitManageWithMemberRead_SearchesForWhomToAdd_AndSendsTheAddition()
    {
        Guid assigned = Guid.NewGuid();
        Guid newcomer = Guid.NewGuid();
        IMemberSocketClient identity = WithoutAdminList([Found(assigned, "Nguyễn An"), Found(newcomer, "Bùi Bình")], id => (OpStatus.NotFound, null));
        (OrganizationUnitMembersScreen screen, IOrganizationUnitSocketClient units) = Limited([assigned], identity, AdminPermissions.UnitManage, AdminPermissions.MemberRead);

        await screen.LoadAsync();

        Assert.True(screen.CanSearch);
        Assert.Equal("Nguyễn An", Assert.Single(screen.Assigned).DisplayName);
        Assert.Equal([newcomer], [.. screen.Candidates.Select(m => m.MemberId)]);
        screen.Add(newcomer);
        Assert.Empty(screen.Candidates);
        Assert.True(await screen.SaveAsync());
        _ = await units.Received(1).ChangeOrganizationUnitMembersAsync(
            Arg.Any<Guid>(), Arg.Is<Guid[]>(ids => ids.Length == 1 && ids[0] == newcomer), Arg.Is<Guid[]>(ids => ids.Length == 0), Arg.Any<CancellationToken>());
        _ = await identity.DidNotReceive().ListMembersForAdminAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WithoutTheAdminList_TheTextFiltersTheAssigned_AndIsSearchedByTheServer()
    {
        Guid binh = Guid.NewGuid();
        Guid an = Guid.NewGuid();
        Guid unread = Guid.NewGuid();
        IMemberSocketClient identity = WithoutAdminList(
            [], id => id == unread ? (OpStatus.NotFound, null) : (OpStatus.Ok, Profile(id, id == binh ? "Bùi Bình" : "Nguyễn An")));
        (OrganizationUnitMembersScreen screen, _) = Limited([binh, an, unread], identity, AdminPermissions.UnitManage, AdminPermissions.MemberRead);
        await screen.LoadAsync();

        screen.Query = "bui";
        screen.PickerQuery = "bui";
        await screen.Search!.Settled.ConfigureAwait(true);

        Assert.Equal([binh], [.. screen.Assigned.Select(m => m.MemberId)]);
        _ = await identity.Received(1).SearchOrganizationMembersAsync("bui", Arg.Any<int>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RemovedMember_StaysAmongThoseToAdd_UntilSaved()
    {
        Guid assigned = Guid.NewGuid();
        IMemberSocketClient identity = WithoutAdminList([], id => (OpStatus.Ok, Profile(id, "Nguyễn An")));
        (OrganizationUnitMembersScreen screen, _) = Limited([assigned], identity, AdminPermissions.UnitManage, AdminPermissions.MemberRead);
        await screen.LoadAsync();

        screen.Remove(assigned);

        Assert.Equal([assigned], [.. screen.Candidates.Select(m => m.MemberId)]);
    }

    [Fact]
    public async Task RemovedMemberWhoIsAlsoFoundBySearch_IsListedOnce()
    {
        Guid assigned = Guid.NewGuid();
        IMemberSocketClient identity = WithoutAdminList([Found(assigned, "Nguyễn An")], _ => (OpStatus.NotFound, null));
        (OrganizationUnitMembersScreen screen, _) = Limited([assigned], identity, AdminPermissions.UnitManage, AdminPermissions.MemberRead);
        await screen.LoadAsync();

        screen.Remove(assigned);

        Assert.Equal([assigned], [.. screen.Candidates.Select(m => m.MemberId)]);
    }

    [Theory]
    [InlineData("all assigned", true)]
    [InlineData("nobody matches", false)]
    [InlineData("more pages", false)]
    [InlineData("failed", false)]
    public async Task WithoutTheAdminList_NobodyToAdd_IsSaidOnlyWhenTheSearchDoesNotSayIt(string answer, bool shown)
    {
        Guid assigned = Guid.NewGuid();
        IMemberSocketClient identity = WithoutAdminList([], _ => (OpStatus.NotFound, null));
        _ = identity.SearchOrganizationMembersAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(answer switch
            {
                "all assigned" => new MemberSearchSnapshot(OpStatus.Ok, [Found(assigned, "Nguyễn An")], false, string.Empty, Guid.Empty),
                "more pages" => new MemberSearchSnapshot(OpStatus.Ok, [Found(assigned, "Nguyễn An")], true, "an", assigned),
                "failed" => new MemberSearchSnapshot(OpStatus.Unavailable, [], false, string.Empty, Guid.Empty),
                _ => new MemberSearchSnapshot(OpStatus.Ok, [], false, string.Empty, Guid.Empty),
            });
        (OrganizationUnitMembersScreen screen, _) = Limited([assigned], identity, AdminPermissions.UnitManage, AdminPermissions.MemberRead);

        await screen.LoadAsync();

        Assert.Empty(screen.Candidates);
        Assert.Equal(shown, screen.ShowsCandidatesEmpty);
    }

    [Fact]
    public async Task WithoutTheAdminList_NobodyToAdd_IsNotSaidWhileTheSearchIsRunning()
    {
        IMemberSocketClient identity = WithoutAdminList([], _ => (OpStatus.NotFound, null));
        TaskCompletionSource<MemberSearchSnapshot> answer = new();
        _ = identity.SearchOrganizationMembersAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(_ => answer.Task);
        (OrganizationUnitMembersScreen screen, _) = Limited([], identity, AdminPermissions.UnitManage, AdminPermissions.MemberRead);

        Task load = screen.LoadAsync();

        Assert.True(screen.Search!.IsLoading);
        Assert.False(screen.ShowsCandidatesEmpty);
        answer.SetResult(new MemberSearchSnapshot(OpStatus.Ok, [], false, string.Empty, Guid.Empty));
        await load.ConfigureAwait(true);
    }

    [Fact]
    public async Task Reload_ForgetsTheNamesReadBefore_AndWhoHadNone()
    {
        Guid renamed = Guid.NewGuid();
        Guid named = Guid.NewGuid();
        bool later = false;
        IMemberSocketClient identity = WithoutAdminList([], id => id == renamed != later
            ? (OpStatus.Ok, Profile(id, "Nguyễn An"))
            : (OpStatus.NotFound, null));
        (OrganizationUnitMembersScreen screen, _) = Limited([renamed, named], identity, AdminPermissions.UnitManage);
        await screen.LoadAsync();

        later = true;
        await screen.LoadAsync();

        Assert.Equal("Nguyễn An", screen.Assigned.Single(m => m.MemberId == named).DisplayName);
        Assert.Equal(string.Empty, screen.Assigned.Single(m => m.MemberId == renamed).DisplayName);
    }

    [Fact]
    public async Task Reload_OffersNamesAgain_AfterARefusal()
    {
        Guid[] assigned = [.. Enumerable.Range(0, MemberReading.LookupBudget + 1).Select(_ => Guid.NewGuid())];
        OpStatus answer = OpStatus.Forbidden;
        IMemberSocketClient identity = WithoutAdminList([], id => (answer, answer == OpStatus.Ok ? Profile(id, "An") : null));
        (OrganizationUnitMembersScreen screen, _) = Limited(assigned, identity, AdminPermissions.UnitManage);
        await screen.LoadAsync();
        Assert.False(screen.HasUnreadNames);

        answer = OpStatus.Ok;
        await screen.LoadAsync();

        Assert.True(screen.HasUnreadNames);
    }

    [Fact]
    public async Task Save_WhileNamesAreBeingRead_ReadsThemAllForTheNewLoad()
    {
        Guid[] assigned = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
        TaskCompletionSource<(OpStatus, MemberProfileSnapshot?)> first = new();
        int asked = 0;
        IMemberSocketClient identity = WithoutAdminList([], id => (OpStatus.Ok, Profile(id, "An")));
        _ = identity.GetMemberProfileAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call => ++asked == 1
            ? first.Task
            : Task.FromResult<(OpStatus, MemberProfileSnapshot?)>((OpStatus.Ok, Profile(call.Arg<Guid>(), "An"))));
        (OrganizationUnitMembersScreen screen, IOrganizationUnitSocketClient units) = Limited(assigned, identity, AdminPermissions.UnitManage);
        Task load = screen.LoadAsync();
        Assert.True(screen.IsNaming);

        screen.Remove(assigned[0]);
        _ = units.ListOrganizationUnitMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, assigned[1..]));
        Assert.True(await screen.SaveAsync());

        Assert.All(screen.Assigned, m => Assert.Equal("An", m.DisplayName));
        Assert.False(screen.HasUnreadNames);
        first.SetResult((OpStatus.NotFound, null));
        await load.ConfigureAwait(true);
        Assert.False(screen.IsNaming);
        Assert.Equal(3, asked);
        Assert.All(screen.Assigned, m => Assert.Equal("An", m.DisplayName));
    }

    [Fact]
    public async Task AdminListRefused_FallsBackToSearchAndProfiles()
    {
        Guid assigned = Guid.NewGuid();
        IMemberSocketClient identity = WithoutAdminList([], id => (OpStatus.Ok, Profile(id, "Nguyễn An")));
        _ = identity.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns((OpStatus.Forbidden, (IReadOnlyList<AdminMemberSnapshot>)[]));
        (OrganizationUnitMembersScreen screen, _) = Limited([assigned], identity, AdminPermissions.UnitManage, AdminPermissions.MemberRead, AdminPermissions.MemberUpdate);

        await screen.LoadAsync();

        Assert.Null(screen.ListErrorKey);
        Assert.Equal("Nguyễn An", Assert.Single(screen.Assigned).DisplayName);
        Assert.NotNull(screen.Search);
    }

    [Fact]
    public async Task AdminListFailed_ShowsTheError_NotAHalfPage()
    {
        IMemberSocketClient identity = Directory(OpStatus.Unavailable, []);
        (OrganizationUnitMembersScreen screen, _) = Limited([Guid.NewGuid()], identity, AdminPermissions.UnitManage, AdminPermissions.MemberRead, AdminPermissions.MemberUpdate);

        await screen.LoadAsync();

        Assert.NotNull(screen.ListErrorKey);
    }

    [Fact]
    public async Task Names_AreAskedForAFewAtATime()
    {
        Guid[] assigned = [.. Enumerable.Range(0, (MemberReading.LookupBudget * 2) + 5).Select(_ => Guid.NewGuid())];
        IMemberSocketClient identity = WithoutAdminList([], id => (OpStatus.Ok, Profile(id, string.Empty)));
        (OrganizationUnitMembersScreen screen, _) = Limited(assigned, identity, AdminPermissions.UnitManage);

        await screen.LoadAsync();
        _ = await identity.Received(MemberReading.LookupBudget).GetMemberProfileAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        Assert.True(screen.HasUnreadNames);
        await screen.LoadMoreNamesAsync();
        await screen.LoadMoreNamesAsync();

        _ = await identity.Received(assigned.Length).GetMemberProfileAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        Assert.False(screen.HasUnreadNames);
        Assert.Equal(assigned.Length, screen.Assigned.Count);
    }

    [Theory]
    [InlineData(OpStatus.Forbidden, false)]
    [InlineData(OpStatus.RateLimited, true)]
    public async Task Names_Refused_StopTheAsking_AndOnlyALimitOffersItAgain(OpStatus answer, bool offeredAgain)
    {
        IMemberSocketClient identity = WithoutAdminList([], _ => (answer, null));
        (OrganizationUnitMembersScreen screen, _) = Limited([Guid.NewGuid(), Guid.NewGuid()], identity, AdminPermissions.UnitManage);

        await screen.LoadAsync();

        _ = await identity.Received(1).GetMemberProfileAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        Assert.Equal(offeredAgain, screen.HasUnreadNames);
        Assert.Null(screen.ListErrorKey);
        Assert.Equal(2, screen.Assigned.Count);
    }

    [Fact]
    public async Task AddThenRemove_ReturnsToClean()
    {
        (OrganizationUnitMembersScreen screen, _, _, Guid b, _) = Build();
        await screen.LoadAsync();

        screen.Add(b);
        screen.Remove(b);

        Assert.False(screen.IsDirty);
    }

    [Fact]
    public async Task Save_Forbidden_KeepsDirtyAndSetsKey()
    {
        (OrganizationUnitMembersScreen screen, IOrganizationUnitSocketClient units, _, Guid b, _) = Build();
        _ = units.ChangeOrganizationUnitMembersAsync(Arg.Any<Guid>(), Arg.Any<Guid[]>(), Arg.Any<Guid[]>(), Arg.Any<CancellationToken>()).Returns((OpStatus.Forbidden, 0, 0));
        await screen.LoadAsync();
        screen.Add(b);

        Assert.False(await screen.SaveAsync());

        Assert.Equal("Error_Forbidden", screen.SaveErrorKey);
        Assert.True(screen.IsDirty);
    }
}
