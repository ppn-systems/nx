// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Sessions;
using Nx.Web.ViewModels.Screens.Access;
using Nx.Web.Pages.People;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Access;

/// <summary>The page of one role: what is unsaved is asked about before the page is left.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Usage", "BL0006", Justification = "The page under test is read through DomRenderer.")]
public sealed class RoleLeaveTests : IAsyncLifetime, IDisposable
{
    private static readonly Guid s_self = Guid.CreateVersion7();

    private readonly FakeSocketSessionFactory _factory = new();
    private readonly List<AdminSession> _created = [];
    private readonly List<ServiceProvider> _providers = [];
    private DomRenderer? _page;
    private LockedHistoryNavigation _navigation = default!;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (ServiceProvider provider in this._providers)
        {
            await provider.DisposeAsync().ConfigureAwait(false);
        }

        foreach (AdminSession admin in this._created)
        {
            await admin.DisposeAsync().ConfigureAwait(false);
        }
    }

    public void Dispose() => this._page?.Dispose();

    [Fact]
    public async Task LeavingWithChanges_Asks_AndNotAfterSaving()
    {
        DomRenderer page = await this.ShowAsync().ConfigureAwait(true);
        Assert.Null(await BarAsync(page).ConfigureAwait(true));

        DomNode name = await page.ByIdAsync("role-name").ConfigureAwait(true);
        await page.RaiseAsync(name, "oninput", new ChangeEventArgs { Value = "Ca trưởng" }).ConfigureAwait(true);
        Assert.NotNull(await BarAsync(page).ConfigureAwait(true));

        await this.GoAsync(page, "roles").ConfigureAwait(true);
        DomNode question = (await QuestionAsync(page).ConfigureAwait(true))!;
        Assert.Equal("roles/new", this._navigation.Relative);
        await page.ClickAsync(question.All().First(static n => n.Has("data-dialog-cancel"))).ConfigureAwait(true);
        Assert.Null(await QuestionAsync(page).ConfigureAwait(true));
        Assert.Equal("roles/new", this._navigation.Relative);

        // Two presses: the review, then the save.
        for (int press = 0; press < 2; press++)
        {
            await page.RaiseAsync(await page.ByIdAsync("role-form").ConfigureAwait(true), "onsubmit", EventArgs.Empty).ConfigureAwait(true);
        }

        await PortalPageHarness.UntilAsync(() => Task.FromResult(this._navigation.Relative == "roles")).ConfigureAwait(true);
        Assert.Null(await QuestionAsync(page).ConfigureAwait(true));
    }

    private static Task<DomNode?> BarAsync(DomRenderer page) => page.FindAsync(static n => n.Attribute("id") == "role-save-bar");

    private static Task<DomNode?> QuestionAsync(DomRenderer page) => page.FindAsync(static n => n.Attribute("role") == "alertdialog");

    private Task GoAsync(DomRenderer page, string address) => page.Dispatcher.InvokeAsync(() => this._navigation.NavigateTo(address));

    private async Task<DomRenderer> ShowAsync()
    {
        ISocketSession session = FakeSocketSessionFactory.NewSession();
        string[] permissions = [.. PermissionCatalog.All.Select(static p => p.Node)];
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_rotated", Guid.CreateVersion7(), s_self, Guid.CreateVersion7(), "Owner", permissions, IsOrganizationAdmin: true)));
        _ = session.Roles.ListOrganizationRolesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, new[] { new OrganizationRoleDefinitionWire { Slug = "owner", DisplayName = "Owner", IsSystem = true, Priority = 100, Permissions = ["*"] } })));
        _ = session.Roles.UpsertOrganizationRoleAsync(default!, default!, default, default!, default!, default)
            .ReturnsForAnyArgs(Task.FromResult((OpStatus.Ok, Guid.CreateVersion7())));
        this._factory.Enqueue(session);

        AdminSession admin = await PortalPageHarness.SignInAsync(this._factory, s_self, new FakeTimeProvider()).ConfigureAwait(true);
        this._created.Add(admin);
        this._navigation = new LockedHistoryNavigation("roles/new");
        RecordingJs js = new();
        ServiceCollection services = PortalPageHarness.Services(admin, new FakeTimeProvider(), this._navigation, js);
        ServiceProvider provider = services.BuildServiceProvider();
        this._providers.Add(provider);
        DomRenderer page = this._page = new DomRenderer(provider, js);
        await page.ShowAsync<RolePage>([]).ConfigureAwait(true);
        await PortalPageHarness.UntilAsync(async () => await page.FindAsync(static n => n.Attribute("id") == "role-name").ConfigureAwait(true) is not null)
            .ConfigureAwait(true);
        return page;
    }
}
