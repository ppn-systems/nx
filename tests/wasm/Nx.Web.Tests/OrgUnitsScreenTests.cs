// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Socket.Abstractions;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

public sealed class OrgUnitsScreenTests
{
    private static OrgUnitWire Unit(string name, OrgUnitKind kind, int members = 0)
        => new() { UnitId = Guid.NewGuid(), Kind = kind, Name = name, RoomId = Guid.NewGuid(), MemberCount = members };

    private static IOrgUnitSocketClient ClientWith(params OrgUnitWire[] units)
    {
        IOrgUnitSocketClient client = Substitute.For<IOrgUnitSocketClient>();
        _ = client.ListOrgUnitsAsync(Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, units));
        return client;
    }

    [Fact]
    public async Task Load_OrdersByKindThenFoldedName_AndFilters()
    {
        IOrgUnitSocketClient client = ClientWith(
            Unit("Zeta", OrgUnitKind.Team), Unit("Đội A", OrgUnitKind.Team), Unit("Lớp 1", OrgUnitKind.Class));
        OrgUnitsScreen screen = new(() => client, static _ => true);

        await screen.LoadAsync();

        Assert.Equal(["Lớp 1", "Đội A", "Zeta"], [.. screen.Units.Select(u => u.Name)]);
        screen.KindFilter = OrgUnitKind.Team;
        Assert.Equal(2, screen.Units.Count);
        Assert.All(screen.Units, u => Assert.Equal(OrgUnitKind.Team, u.Kind));
    }

    [Fact]
    public async Task Load_Forbidden_SetsErrorKey()
    {
        IOrgUnitSocketClient client = Substitute.For<IOrgUnitSocketClient>();
        _ = client.ListOrgUnitsAsync(Arg.Any<CancellationToken>()).Returns((OpStatus.Forbidden, Array.Empty<OrgUnitWire>()));
        OrgUnitsScreen screen = new(() => client, static _ => true);

        await screen.LoadAsync();

        Assert.Equal("Error_Forbidden", screen.ListErrorKey);
    }

    [Fact]
    public async Task Save_Conflict_KeepsEditorOpenWithNameInUseKey()
    {
        IOrgUnitSocketClient client = ClientWith();
        _ = client.UpsertOrgUnitAsync(Guid.Empty, OrgUnitKind.Class, "A", Arg.Any<CancellationToken>())
            .Returns((OpStatus.Conflict, Guid.Empty, Guid.Empty));
        OrgUnitsScreen screen = new(() => client, static _ => true);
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
        IOrgUnitSocketClient client = ClientWith();
        OrgUnitsScreen screen = new(() => client, static _ => true);
        screen.OpenCreate();

        bool saved = await screen.SaveAsync();

        Assert.False(saved);
        Assert.Equal("Units_Error_NameRequired", screen.EditorErrorKey);
        _ = await client.DidNotReceive().UpsertOrgUnitAsync(default, default, default!, default);
    }

    [Fact]
    public async Task Rename_KeepsKind_AndReloads()
    {
        OrgUnitWire existing = Unit("Old", OrgUnitKind.Campus);
        IOrgUnitSocketClient client = ClientWith(existing);
        _ = client.UpsertOrgUnitAsync(existing.UnitId, OrgUnitKind.Campus, "New", Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, existing.UnitId, existing.RoomId));
        OrgUnitsScreen screen = new(() => client, static _ => true);
        await screen.LoadAsync();

        screen.OpenEdit(screen.Units[0]);
        Assert.True(screen.Draft!.IsEdit);
        screen.Draft.Name = "New";
        bool saved = await screen.SaveAsync();

        Assert.True(saved);
        Assert.Null(screen.Draft);
        _ = await client.Received(2).ListOrgUnitsAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Delete_RemovesRowOnSuccess_AndKeepsDialogOnFailure()
    {
        OrgUnitWire a = Unit("A", OrgUnitKind.Class);
        IOrgUnitSocketClient client = ClientWith(a);
        _ = client.DeleteOrgUnitAsync(a.UnitId, Arg.Any<CancellationToken>())
            .Returns(OpStatus.Forbidden, OpStatus.Ok);
        OrgUnitsScreen screen = new(() => client, static _ => true);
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
        IOrgUnitSocketClient client = ClientWith();
        Assert.True(new OrgUnitsScreen(() => client, n => n == AdminPermissions.UnitManage).CanManage);
        Assert.False(new OrgUnitsScreen(() => client, static _ => false).CanManage);
    }

    [Fact]
    public void NavItem_UnitsGatedByUnitManage_AfterRoles()
    {
        NavItem[] with = NavItem.For(n => n is AdminPermissions.RoleRead or AdminPermissions.UnitManage);
        Assert.Equal(["roles", "units", "sessions"], [.. with.Select(i => i.Href)]);
        NavItem[] without = NavItem.For(n => n == AdminPermissions.RoleRead);
        Assert.DoesNotContain(without, i => i.Href == "units");
    }

    [Fact]
    public void AuditText_MapsOrgUnitActions()
    {
        foreach (AuditAction action in new[] { AuditAction.OrgUnitCreated, AuditAction.OrgUnitUpdated, AuditAction.OrgUnitDeleted, AuditAction.OrgUnitMembersChanged })
        {
            Assert.True(AuditText.IsKnown(action));
            Assert.Equal($"Audit_Sentence_{(byte)action}", AuditText.SentenceKey(action));
            Assert.Equal($"Audit_Name_{(byte)action}", AuditText.NameKey(action));
        }
    }
}
