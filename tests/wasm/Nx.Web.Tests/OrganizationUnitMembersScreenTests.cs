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
