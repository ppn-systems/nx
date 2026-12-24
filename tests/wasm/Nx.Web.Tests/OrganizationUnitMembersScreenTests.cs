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
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.ViewModels.Screens;
using Xunit;

namespace Nx.Web.Tests;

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
        Assert.Empty(screen.Assigned);
        screen.Query = string.Empty;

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

        Assert.Equal([b], [.. screen.Candidates.Select(m => m.MemberId)]);
        Assert.Empty(screen.Assigned);
    }

    [Fact]
    public async Task Save_DisabledUntilChanged_ThenSendsFullList()
    {
        (OrganizationUnitMembersScreen screen, IOrganizationUnitSocketClient units, Guid a, Guid b, _) = Build();
        _ = units.SetOrganizationUnitMembersAsync(Arg.Any<Guid>(), Arg.Any<Guid[]>(), Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, 1, 0));
        await screen.LoadAsync();
        Assert.False(await screen.SaveAsync());

        screen.Add(b);
        Assert.True(screen.IsDirty);
        Assert.True(await screen.SaveAsync());

        _ = await units.Received(1).SetOrganizationUnitMembersAsync(
            Arg.Any<Guid>(),
            Arg.Is<Guid[]>(ids => ids.Length == 2 && ids.Contains(a) && ids.Contains(b)),
            Arg.Any<CancellationToken>());
        Assert.Equal((1, 0), screen.LastResult);
        Assert.False(screen.IsDirty);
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
        _ = units.SetOrganizationUnitMembersAsync(Arg.Any<Guid>(), Arg.Any<Guid[]>(), Arg.Any<CancellationToken>()).Returns((OpStatus.Forbidden, 0, 0));
        await screen.LoadAsync();
        screen.Add(b);

        Assert.False(await screen.SaveAsync());

        Assert.Equal("Error_Forbidden", screen.SaveErrorKey);
        Assert.True(screen.IsDirty);
    }
}
