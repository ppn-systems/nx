// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Units;
using Nx.Socket.Abstractions;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

public sealed class OrganizationUnitsScreenTests
{
    private static OrganizationUnitWire Unit(string name, OrganizationUnitKind kind, int members = 0)
        => new() { UnitId = Guid.NewGuid(), Kind = kind, Name = name, RoomId = Guid.NewGuid(), MemberCount = members };

    private static IOrganizationUnitSocketClient ClientWith(params OrganizationUnitWire[] units)
    {
        IOrganizationUnitSocketClient client = Substitute.For<IOrganizationUnitSocketClient>();
        _ = client.ListOrganizationUnitsAsync(Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, units));
        return client;
    }

    [Fact]
    public async Task Load_OrdersByKindThenFoldedName_AndFilters()
    {
        IOrganizationUnitSocketClient client = ClientWith(
            Unit("Zeta", OrganizationUnitKind.Team), Unit("Đội A", OrganizationUnitKind.Team), Unit("Lớp 1", OrganizationUnitKind.Class));
        OrganizationUnitsScreen screen = new(() => client, static _ => true);

        await screen.LoadAsync();

        Assert.Equal(["Lớp 1", "Đội A", "Zeta"], [.. screen.Units.Select(u => u.Name)]);
        screen.KindFilter = OrganizationUnitKind.Team;
        Assert.Equal(2, screen.Units.Count);
        Assert.All(screen.Units, u => Assert.Equal(OrganizationUnitKind.Team, u.Kind));
    }

    [Fact]
    public async Task Load_Forbidden_SetsErrorKey()
    {
        IOrganizationUnitSocketClient client = Substitute.For<IOrganizationUnitSocketClient>();
        _ = client.ListOrganizationUnitsAsync(Arg.Any<CancellationToken>()).Returns((OpStatus.Forbidden, Array.Empty<OrganizationUnitWire>()));
        OrganizationUnitsScreen screen = new(() => client, static _ => true);

        await screen.LoadAsync();

        Assert.Equal("Error_Forbidden", screen.ListErrorKey);
    }

    [Fact]
    public async Task Save_Conflict_KeepsEditorOpenWithNameInUseKey()
    {
        IOrganizationUnitSocketClient client = ClientWith();
        _ = client.UpsertOrganizationUnitAsync(Guid.Empty, OrganizationUnitKind.Class, "A", Arg.Any<CancellationToken>())
            .Returns((OpStatus.Conflict, Guid.Empty, Guid.Empty));
        OrganizationUnitsScreen screen = new(() => client, static _ => true);
        screen.OpenCreate();
        screen.Draft!.Name = "  A ";

        bool saved = await screen.SaveAsync();

        Assert.False(saved);
        Assert.NotNull(screen.Draft);
        Assert.Equal("Units_Error_NameInUse", screen.EditorErrorKey);
    }

    [Fact]
    public async Task Save_EmptyName_DoesNotCallServer()
    {
        IOrganizationUnitSocketClient client = ClientWith();
        OrganizationUnitsScreen screen = new(() => client, static _ => true);
        screen.OpenCreate();

        bool saved = await screen.SaveAsync();

        Assert.False(saved);
        Assert.Equal("Units_Error_NameRequired", screen.EditorErrorKey);
        _ = await client.DidNotReceive().UpsertOrganizationUnitAsync(default, default, default!, default);
    }

    [Fact]
    public async Task Rename_KeepsKind_AndReloads()
    {
        OrganizationUnitWire existing = Unit("Old", OrganizationUnitKind.Campus);
        IOrganizationUnitSocketClient client = ClientWith(existing);
        _ = client.UpsertOrganizationUnitAsync(existing.UnitId, OrganizationUnitKind.Campus, "New", Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, existing.UnitId, existing.RoomId));
        OrganizationUnitsScreen screen = new(() => client, static _ => true);
        await screen.LoadAsync();

        screen.OpenEdit(screen.Units[0]);
        Assert.True(screen.Draft!.IsEdit);
        screen.Draft.Name = "New";
        bool saved = await screen.SaveAsync();

        Assert.True(saved);
        Assert.Null(screen.Draft);
        _ = await client.Received(2).ListOrganizationUnitsAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Delete_RemovesRowOnSuccess_AndKeepsDialogOnFailure()
    {
        OrganizationUnitWire a = Unit("A", OrganizationUnitKind.Class);
        IOrganizationUnitSocketClient client = ClientWith(a);
        _ = client.DeleteOrganizationUnitAsync(a.UnitId, Arg.Any<CancellationToken>())
            .Returns(OpStatus.Forbidden, OpStatus.Ok);
        OrganizationUnitsScreen screen = new(() => client, static _ => true);
        await screen.LoadAsync();

        screen.RequestDelete(screen.Units[0]);
        Assert.False(await screen.ConfirmDeleteAsync());
        Assert.Equal("Error_Forbidden", screen.DeleteErrorKey);
        Assert.NotNull(screen.PendingDelete);

        Assert.True(await screen.ConfirmDeleteAsync());
        Assert.Empty(screen.Units);
        Assert.Null(screen.PendingDelete);
    }

    [Fact]
    public void CanManage_FollowsPermission()
    {
        IOrganizationUnitSocketClient client = ClientWith();
        Assert.True(new OrganizationUnitsScreen(() => client, n => n == AdminPermissions.UnitManage).CanManage);
        Assert.False(new OrganizationUnitsScreen(() => client, static _ => false).CanManage);
    }

    [Fact]
    public void NavItem_UnitsGatedByUnitManage_AfterRoles()
    {
        NavItem[] with = NavItem.For(n => n is AdminPermissions.RoleRead or AdminPermissions.UnitManage);
        Assert.Equal(["overview", "roles", "units", "sessions"], [.. with.Select(i => i.Href)]);
        NavItem[] without = NavItem.For(n => n == AdminPermissions.RoleRead);
        Assert.DoesNotContain(without, i => i.Href == "units");
    }

    [Fact]
    public void AuditText_MapsOrganizationUnitActions()
    {
        foreach (AuditAction action in new[] { AuditAction.OrganizationUnitCreated, AuditAction.OrganizationUnitUpdated, AuditAction.OrganizationUnitDeleted, AuditAction.OrganizationUnitMembersChanged })
        {
            Assert.True(AuditText.IsKnown(action));
            Assert.Equal($"Audit_Sentence_{(byte)action}", AuditText.SentenceKey(action));
            Assert.Equal($"Audit_Name_{(byte)action}", AuditText.NameKey(action));
        }
    }
}
