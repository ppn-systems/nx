// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Units;
using Nx.Socket.Identity.Abstractions;
using Nx.Web.ViewModels.Screens.Organization;
using Xunit;

namespace Nx.Web.Tests.Organization;

public sealed class OrganizationUnitsScreenCacheTests
{
    private static OrganizationUnitWire Unit(string name, OrganizationUnitKind kind)
        => new() { UnitId = Guid.NewGuid(), Kind = kind, Name = name, RoomId = Guid.NewGuid(), MemberCount = 0 };

    private static async Task<(OrganizationUnitsScreen Screen, IOrganizationUnitSocketClient Client, OrganizationUnitWire[] Units)> LoadedAsync()
    {
        OrganizationUnitWire[] units =
        [
            Unit("Zeta", OrganizationUnitKind.Team),
            Unit("Đội A", OrganizationUnitKind.Team),
            Unit("Lớp 1", OrganizationUnitKind.Class),
        ];
        IOrganizationUnitSocketClient client = Substitute.For<IOrganizationUnitSocketClient>();
        _ = client.ListOrganizationUnitsAsync(Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, units));
        OrganizationUnitsScreen screen = new(() => client, static _ => true);
        await screen.LoadAsync().ConfigureAwait(false);
        return (screen, client, units);
    }

    [Fact]
    public async Task Units_SameInstanceUntilStateChanges()
    {
        (OrganizationUnitsScreen screen, _, _) = await LoadedAsync();

        Assert.Same(screen.Units, screen.Units);
    }

    [Fact]
    public async Task Units_RebuiltWhenKindFilterChanges()
    {
        (OrganizationUnitsScreen screen, _, _) = await LoadedAsync();
        System.Collections.Generic.IReadOnlyList<OrganizationUnitRow> before = screen.Units;

        screen.KindFilter = OrganizationUnitKind.Team;

        Assert.NotSame(before, screen.Units);
        Assert.Equal(["Đội A", "Zeta"], [.. screen.Units.Select(u => u.Name)]);

        screen.KindFilter = OrganizationUnitKind.None;
        Assert.Equal(["Lớp 1", "Đội A", "Zeta"], [.. screen.Units.Select(u => u.Name)]);
    }

    [Fact]
    public async Task Units_RebuiltAfterDelete()
    {
        (OrganizationUnitsScreen screen, IOrganizationUnitSocketClient client, OrganizationUnitWire[] units) = await LoadedAsync();
        _ = client.DeleteOrganizationUnitAsync(units[1].UnitId, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        System.Collections.Generic.IReadOnlyList<OrganizationUnitRow> before = screen.Units;
        screen.RequestDelete(Assert.Single(screen.Units, u => u.UnitId == units[1].UnitId));

        Assert.True(await screen.ConfirmDeleteAsync());

        Assert.NotSame(before, screen.Units);
        Assert.Equal(["Lớp 1", "Zeta"], [.. screen.Units.Select(u => u.Name)]);
    }

    [Fact]
    public async Task Units_RebuiltAfterReload()
    {
        (OrganizationUnitsScreen screen, IOrganizationUnitSocketClient client, _) = await LoadedAsync();
        System.Collections.Generic.IReadOnlyList<OrganizationUnitRow> before = screen.Units;
        _ = client.ListOrganizationUnitsAsync(Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, new[] { Unit("Mới", OrganizationUnitKind.Class) }));

        await screen.LoadAsync();

        Assert.NotSame(before, screen.Units);
        Assert.Equal(["Mới"], [.. screen.Units.Select(u => u.Name)]);
    }
}
