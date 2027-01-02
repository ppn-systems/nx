// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Common;
using NSubstitute;
using Nx.Socket.Identity.Abstractions;
using Nx.Web.ViewModels.Screens.Access;
using Xunit;

namespace Nx.Web.Tests.Access;

public sealed class RolesScreenTests
{
    [Fact]
    public async Task EditorCatalog_ListsEveryKnownPermissionAndKeepsUnknownAndCombinedEntries()
    {
        IRoleSocketClient client = ClientWith(
            Role("owner", system: true, "*"),
            Role("b", system: false, "chat.*", "future.node.read"));
        RolesScreen screen = new(() => client, static _ => true);

        await screen.LoadAsync();

        Assert.Equal(["combined", "other"], screen.EditorCatalog.Select(static g => g.Key).TakeLast(2));
        Assert.Equal(["*", "chat.*"], screen.EditorCatalog.Single(static g => g.Key == "combined").Nodes);
        Assert.Equal(["future.node.read"], screen.EditorCatalog.Single(static g => g.Key == "other").Nodes);
        Assert.Equal(
            PermissionCatalog.All.Select(static p => p.Node).Order(StringComparer.Ordinal),
            screen.EditorCatalog.Where(static g => g.Key is not ("combined" or "other"))
                .SelectMany(static g => g.Nodes).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Comparison_OpensWithThreeRolesAtMost()
    {
        IRoleSocketClient client = ClientWith(
            Role("a", system: false, "chat.message.post"), Role("b", system: false, "chat.message.post"),
            Role("c", system: false, "chat.message.post"), Role("d", system: false, "chat.message.post"));
        RolesScreen screen = new(() => client, static _ => true);

        await screen.LoadAsync();

        Assert.Equal(RoleComparison.ColumnsAtFirst, screen.Comparison.Columns.Count);
        Assert.DoesNotContain(screen.Comparison.Columns, static r => r.Slug == "owner");
    }

    [Fact]
    public async Task Save_ANameASystemRoleIsShownUnder_IsRefused_AndAStoredOneSavesAfterRenaming()
    {
        OrganizationRoleDefinitionWire stored = new() { Slug = "bgh", DisplayName = "Quản trị viên", Priority = 10, Permissions = ["chat.message.post"] };
        IRoleSocketClient client = ClientWith(stored);
        _ = client.UpsertOrganizationRoleAsync(default!, default!, default, default!, default!, default)
            .ReturnsForAnyArgs(Task.FromResult((OpStatus.Ok, Guid.CreateVersion7())));
        RolesScreen screen = new(() => client, static _ => true);
        await screen.LoadAsync();
        Assert.Equal("Quản trị viên", RoleNaming.Of(screen.Roles[0], static key => key));
        screen.OpenEdit(screen.Roles[0]);

        Assert.False(await screen.ReviewAsync());
        Assert.False(await screen.SaveAsync());
        Assert.Equal("Roles_Error_SystemName", screen.EditorErrorKey);

        screen.Draft!.DisplayName = "Ban giám hiệu";

        Assert.True(await screen.SaveAsync());
    }

    [Fact]
    public async Task Save_WhenTheOrganizationHasAllTheCustomRolesAllowed_SaysSoAndKeepsTheForm()
    {
        IRoleSocketClient client = ClientWith(Role("owner", system: true, "*"));
        _ = client.UpsertOrganizationRoleAsync(default!, default!, default, default!, default!, default)
            .ReturnsForAnyArgs(Task.FromResult((OpStatus.Conflict, Guid.Empty)));
        RolesScreen screen = new(() => client, static _ => true);
        await screen.LoadAsync();
        screen.OpenCreate();
        screen.Draft!.Slug = "one-more";
        screen.Draft.DisplayName = "One more";
        Assert.True(await screen.ReviewAsync());

        Assert.False(await screen.SaveAsync());

        Assert.Equal("Roles_Error_Limit", screen.EditorErrorKey);
        Assert.False(screen.Draft!.IsReviewing);
        Assert.Equal("one-more", screen.Draft.Slug);
        Assert.Equal("One more", screen.Draft.DisplayName);
        foreach (string file in new[] { "Resources/Strings.resx", "Resources/Strings.en.resx" })
        {
            Assert.Contains(XDocument.Parse(PortalAssets.ReadSource(file)).Root!.Elements("data"), static d => d.Attribute("name")!.Value == "Roles_Error_Limit");
        }
    }

    [Fact]
    public async Task SystemRole_IsReadOnly()
    {
        IRoleSocketClient client = ClientWith(Role("owner", system: true, "*"));
        RolesScreen screen = new(() => client, static _ => true);
        await screen.LoadAsync();
        OrganizationRoleDefinitionWire owner = screen.Roles[0];

        screen.OpenEdit(owner);
        screen.RequestDelete(owner);

        Assert.True(RolesScreen.IsReadOnly(owner));
        Assert.Null(screen.Draft);
        Assert.Null(screen.PendingDeleteSlug);
    }

    [Fact]
    public async Task Delete_Ok_RemovesRoleFromList()
    {
        IRoleSocketClient client = ClientWith(Role("owner", system: true, "*"), Role("custom", system: false, "chat.message.post"));
        _ = client.DeleteOrganizationRoleAsync("custom", Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        RolesScreen screen = new(() => client, static _ => true);
        await screen.LoadAsync();

        screen.RequestDelete(screen.Roles[1]);
        bool deleted = await screen.ConfirmDeleteAsync();

        Assert.True(deleted);
        _ = Assert.Single(screen.Roles);
        Assert.Equal("owner", screen.Roles[0].Slug);
        Assert.Null(screen.PendingDeleteSlug);
    }

    private static IRoleSocketClient ClientWith(params OrganizationRoleDefinitionWire[] roles)
    {
        IRoleSocketClient client = Substitute.For<IRoleSocketClient>();
        _ = client.ListOrganizationRolesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, roles)));
        return client;
    }

    private static OrganizationRoleDefinitionWire Role(string slug, bool system, params string[] permissions)
        => new() { Slug = slug, DisplayName = slug, IsSystem = system, Permissions = permissions };

    [Fact]
    public async Task Load_OlderResponseArrivingLast_DoesNotOverwriteNewer()
    {
        IRoleSocketClient client = Substitute.For<IRoleSocketClient>();
        TaskCompletionSource<(OpStatus, OrganizationRoleDefinitionWire[])> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        _ = client.ListOrganizationRolesAsync(Arg.Any<CancellationToken>()).Returns(_ =>
            Interlocked.Increment(ref calls) == 1 ? gate.Task : Task.FromResult((OpStatus.Ok, new[] { Role("newer", system: false, "audit") })));
        RolesScreen screen = new(() => client, static _ => true);

        Task older = screen.LoadAsync();
        await screen.LoadAsync();
        gate.SetResult((OpStatus.Ok, [Role("older", system: false, "chat.message.post")]));
        await older.ConfigureAwait(true);

        Assert.Equal("newer", Assert.Single(screen.Roles).Slug);
        Assert.False(screen.IsLoading);
    }
}
