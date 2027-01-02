// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.Sessions;
using Nx.Web.Pages.Organization;
using Nx.Web.ViewModels.Screens.Organization;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Organization;

/// <summary>Renders the real unit page over a real <see cref="AdminSession"/>. Without resources a text is its key.</summary>
public sealed class OrganizationUnitMembersPageTests : IAsyncLifetime
{
    private static readonly Guid s_self = Guid.CreateVersion7();
    private static readonly Guid s_unit = Guid.CreateVersion7();

    private readonly FakeSocketSessionFactory _factory = new();
    private readonly InMemoryVault _vault = new();
    private readonly List<AdminSession> _created = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (AdminSession admin in this._created)
        {
            await admin.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Page_WithoutTheAdminList_ShowsTheMemberWithoutAName_AndOffersToAddOnlyWhoMaySearch(bool maySearch)
    {
        string[] permissions = maySearch
            ? [AdminPermissions.UnitManage, AdminPermissions.MemberRead]
            : [AdminPermissions.UnitManage];
        ISocketSession client = this.Enqueue(permissions, Guid.CreateVersion7());
        AdminSession admin = await this.SignInAsync().ConfigureAwait(true);
        using ServiceProvider provider = Services(admin, new RecordingActivator());
        HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
        await using ConfiguredAsyncDisposable scope = renderer.ConfigureAwait(true);

        string html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent root = await renderer.RenderComponentAsync<UnitMembers>(Parameters()).ConfigureAwait(true);
            await root.QuiescenceTask.ConfigureAwait(true);
            return root.ToHtmlString();
        }).ConfigureAwait(true);

        Assert.Contains("UnitMembers_Unnamed", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Error_Forbidden", html, StringComparison.Ordinal);
        Assert.Equal(maySearch, html.Contains("unit-members-add", StringComparison.Ordinal));
        _ = await client.Members.DidNotReceive().ListMembersForAdminAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task LoadNamesButton_AsksForTheNextNames()
    {
        Guid[] assigned = [.. Enumerable.Range(0, MemberReading.LookupBudget + 1).Select(_ => Guid.CreateVersion7())];
        ISocketSession client = this.Enqueue([AdminPermissions.UnitManage], assigned);
        AdminSession admin = await this.SignInAsync().ConfigureAwait(true);
        using ServiceProvider provider = Services(admin, new RecordingActivator());
        using ButtonRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>(), "unit-members-names");
        await renderer.Dispatcher.InvokeAsync(() => renderer.RenderAsync<UnitMembers>(Parameters())).ConfigureAwait(true);
        client.Members.ClearReceivedCalls();

        await renderer.ClickAsync().ConfigureAwait(true);

        _ = await client.Members.Received(1).GetMemberProfileAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Page_SaysWhenThereAreTooManyChanges_AndDropsTheWaitingSearchWhenLeft()
    {
        Guid[] assigned = [.. Enumerable.Range(0, 2501).Select(_ => Guid.CreateVersion7())];
        ISocketSession client = this.Enqueue([AdminPermissions.UnitManage, AdminPermissions.MemberRead], assigned);
        AdminSession admin = await this.SignInAsync().ConfigureAwait(true);
        RecordingActivator activator = new();
        using ServiceProvider provider = Services(admin, activator);
        HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
        OrganizationUnitMembersScreen screen;
        await using (renderer.ConfigureAwait(true))
        {
            Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent root =
                await renderer.Dispatcher.InvokeAsync(() => renderer.RenderComponentAsync<UnitMembers>(Parameters())).ConfigureAwait(true);
            UnitMembers page = activator.Created.OfType<UnitMembers>().Single();
            screen = (OrganizationUnitMembersScreen)typeof(UnitMembers)
                .GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page)!;

            string html = await renderer.Dispatcher.InvokeAsync(() =>
            {
                foreach (Guid id in assigned)
                {
                    screen.Remove(id);
                }

                for (int i = 0; i < 2500; i++)
                {
                    screen.Add(Guid.CreateVersion7());
                }

                // Typing in the filter is what makes the page draw again.
                screen.PickerQuery = "x";
                ((IHandleEvent)page).HandleEventAsync(new EventCallbackWorkItem(static () => { }), null).GetAwaiter().GetResult();
                return root.ToHtmlString();
            }).ConfigureAwait(true);

            Assert.Contains("Units_Error_TooManyChanges", html, StringComparison.Ordinal);
            // A search that is still waiting when the page is left must never be sent.
            await renderer.Dispatcher.InvokeAsync(() => { screen.PickerQuery = "left"; }).ConfigureAwait(true);
        }

        await screen.Search!.Settled.ConfigureAwait(true);
        _ = await client.Members.DidNotReceive()
            .SearchOrganizationMembersAsync("left", Arg.Any<int>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    private static ParameterView Parameters()
        => ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(UnitMembers.UnitId)] = s_unit });

    private static ServiceProvider Services(AdminSession admin, IComponentActivator activator)
    {
        ServiceCollection services = PortalPageHarness.Services(admin, new FakeTimeProvider(), new FixedNavigation("units"), Substitute.For<IJSRuntime>());
        _ = services.AddSingleton(activator);
        return services.BuildServiceProvider();
    }

    private ISocketSession Enqueue(string[] permissions, params Guid[] assigned)
    {
        ISocketSession session = FakeSocketSessionFactory.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_rotated", Guid.CreateVersion7(), s_self, Guid.CreateVersion7(), "Unit keeper", permissions)));
        _ = session.Units.ListOrganizationUnitMembersAsync(s_unit, Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, assigned)));
        _ = session.Members.SearchOrganizationMembersAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new MemberSearchSnapshot(OpStatus.Ok, [], false, string.Empty, Guid.Empty)));
        _ = session.Members.GetMemberProfileAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, MemberProfileSnapshot?)>((OpStatus.NotFound, null)));
        this._factory.Enqueue(session);
        return session;
    }

    private async Task<AdminSession> SignInAsync()
    {
        AdminSession admin = await PortalPageHarness.SignInAsync(this._factory, s_self, new FakeTimeProvider(), this._vault).ConfigureAwait(true);
        this._created.Add(admin);
        return admin;
    }

    private sealed class RecordingActivator : IComponentActivator
    {
        public List<IComponent> Created { get; } = [];

        public IComponent CreateInstance([System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type componentType)
        {
            IComponent component = (IComponent)Activator.CreateInstance(componentType)!;
            this.Created.Add(component);
            return component;
        }
    }
}
