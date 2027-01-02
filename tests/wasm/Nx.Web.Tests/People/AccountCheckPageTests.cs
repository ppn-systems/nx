// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.StaffRecords;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.Sessions;
using Nx.Socket.Identity.StaffRecords;
using Nx.Web.Pages;
using Nx.Web.Pages.People;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Screens.People.Bulk;
using Nx.Web.ViewModels.Screens.StaffRecords;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.People;

/// <summary>Renders the real member list and overview over a real session. Without resources a text is its key.</summary>
public sealed class AccountCheckPageTests : IAsyncLifetime
{
    private static readonly Guid s_self = Guid.CreateVersion7();

    private readonly FakeSocketSessionFactory _factory = new();
    private readonly InMemoryVault _vault = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 24, 12, 0, 0, TimeSpan.Zero));
    private readonly TestNavigation _navigation = new();
    private ISocketSession? _session;
    private readonly List<AdminSession> _created = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (AdminSession admin in this._created)
        {
            await admin.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task Members_AddressChoosesTheOption_AndFiltersTheRows()
    {
        string html = await this.HtmlAsync<Members>("members?check=not-yet-in", EveryPermission.ButStaffRecords).ConfigureAwait(true);

        foreach (string option in new[] { "not-yet-in", "unseen-30", "unseen-90", "role-ending", "elevated" })
        {
            Assert.Contains($"value=\"{option}\"", html, StringComparison.Ordinal);
        }

        Assert.Contains("value=\"not-yet-in\" selected", html, StringComparison.Ordinal);
        Assert.Contains("Newcomer", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Regular", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Members_WithoutReadableRoles_OffersNoElevatedChoice()
    {
        string html = await this.HtmlAsync<Members>("members?check=elevated", [AdminPermissions.MemberRead, AdminPermissions.MemberUpdate]).ConfigureAwait(true);

        Assert.Contains("members-check", html, StringComparison.Ordinal);
        Assert.DoesNotContain("value=\"elevated\"", html, StringComparison.Ordinal);
        Assert.Contains("Regular", html, StringComparison.Ordinal);
        Assert.Contains("Newcomer", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Members_PickingAChoice_WritesTheAddress_AndGoingBackRestoresTheList()
    {
        this._navigation.Go("members");
        AdminSession admin = await this.SignInAsync(EveryPermission.ButStaffRecords).ConfigureAwait(true);
        using ServiceProvider provider = this.Services(admin);
        SelectRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>(), "members-check");
        await using ConfiguredAsyncDisposable scope = renderer.ConfigureAwait(true);
        await renderer.Dispatcher.InvokeAsync(renderer.RenderAsync<Members>).ConfigureAwait(true);
        Assert.Contains("Regular", renderer.Texts);

        await renderer.ChangeAsync("not-yet-in").ConfigureAwait(true);

        Assert.Equal("https://admin.example.com/members?check=not-yet-in", this._navigation.Uri);
        Assert.Equal("not-yet-in", renderer.Value);
        Assert.DoesNotContain("Regular", renderer.Texts);

        await renderer.Dispatcher.InvokeAsync(() => this._navigation.Go("members")).ConfigureAwait(true);

        Assert.Equal(string.Empty, renderer.Value);
        Assert.Contains("Regular", renderer.Texts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // Who reads staff records gets the list of people in place of the list of accounts.
    public async Task Members_WithARunInProgress_AsksBeforeLeavingThePage_NotOnAChangeOfChoice(bool readsStaffRecords)
    {
        this._navigation.Go("members");
        AdminSession admin = await this.SignInAsync(readsStaffRecords ? ["*"] : EveryPermission.ButStaffRecords).ConfigureAwait(true);
        using ServiceProvider provider = this.Services(admin);
        SelectRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>(), "members-check");
        await using ConfiguredAsyncDisposable scope = renderer.ConfigureAwait(true);
        await renderer.Dispatcher.InvokeAsync(renderer.RenderAsync<Members>).ConfigureAwait(true);
        MembersScreen screen = (MembersScreen)typeof(Members)
            .GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(renderer.Page)!;
        TaskCompletionSource<OpStatus> held = new();
        _ = this._session!.Members.SetMemberDisabledAsync(Arg.Any<Guid>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(held.Task);
        Task run = Task.CompletedTask;
        await renderer.Dispatcher.InvokeAsync(() =>
        {
            screen.Bulk.SetAllVisible(true);
            screen.Bulk.Open(BulkAction.Lock);
            run = screen.Bulk.ConfirmAsync();
        }).ConfigureAwait(true);
        Assert.True(screen.Bulk.Runner.IsRunning);

        // The confirm of the browser answers no.
        bool stayed = false;
        bool left = false;
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            stayed = await this._navigation.AllowsAsync("members?check=not-yet-in").ConfigureAwait(true);
            left = await this._navigation.AllowsAsync("overview").ConfigureAwait(true);
        }).ConfigureAwait(true);

        Assert.True(stayed);
        Assert.False(left);
        screen.Bulk.Abort();
        _ = held.TrySetResult(OpStatus.Ok);
        await run.ConfigureAwait(true);
    }

    [Fact]
    public async Task Overview_TheNotYetInFigure_LinksToItsList()
    {
        string html = await this.HtmlAsync<Overview>("overview", [AdminPermissions.MemberRead, AdminPermissions.MemberUpdate]).ConfigureAwait(true);

        Assert.Contains("href=\"members?check=not-yet-in\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Overview_WithoutTheRightToTheList_HasNoLinkToIt()
    {
        string html = await this.HtmlAsync<Overview>("overview", [AdminPermissions.MemberRead]).ConfigureAwait(true);

        Assert.DoesNotContain("members?check=", html, StringComparison.Ordinal);
    }

    // Signs in with these rights, goes to the address and renders the page once.
    private async Task<string> HtmlAsync<TPage>(string address, string[] permissions)
        where TPage : IComponent
    {
        this._navigation.Go(address);
        AdminSession admin = await this.SignInAsync(permissions).ConfigureAwait(true);
        using ServiceProvider provider = this.Services(admin);
        HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
        await using ConfiguredAsyncDisposable scope = renderer.ConfigureAwait(true);
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            Microsoft.AspNetCore.Components.Web.HtmlRendering.HtmlRootComponent root = await renderer.RenderComponentAsync<TPage>().ConfigureAwait(true);
            await root.QuiescenceTask.ConfigureAwait(true);
            return root.ToHtmlString();
        }).ConfigureAwait(true);
    }

    private ServiceProvider Services(AdminSession admin)
    {
        ServiceCollection services = PortalPageHarness.Services(admin, this._time, this._navigation, Substitute.For<IJSRuntime>());
        _ = services.AddPortraits();
        // A factory, so that the provider disposes the screen.
        _ = services.AddSingleton(_ => new StaffReminderWatch(() => null, admin.Can, () => admin.IsOrganizationAdmin, this._time));
        _ = services.AddSingleton(_ => new ChannelAccountsScreen(() => null, admin.Can, this._time));
        return services.BuildServiceProvider();
    }

    private async Task<AdminSession> SignInAsync(string[] permissions)
    {
        ISocketSession session = FakeSocketSessionFactory.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_rotated", Guid.CreateVersion7(), s_self, Guid.CreateVersion7(), "Owner", permissions)));
        long seen = this._time.GetUtcNow().ToUnixTimeMilliseconds();
        IReadOnlyList<AdminMemberSnapshot> members =
        [
            new(Guid.CreateVersion7(), "Regular", "regular@acme.test", MemberStatus.Active, false, [RoleGrantWire.Permanent("member")], seen, 1, 1),
            new(Guid.CreateVersion7(), "Newcomer", "newcomer@acme.test", MemberStatus.Invited, true, [RoleGrantWire.Permanent("member")], 0, 1, 0),
        ];
        _ = session.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, members)));

        // The list of people: the same two accounts, filtered the way the server filters them.
        _ = session.StaffRecords.ListPeopleAsync(default!, default).ReturnsForAnyArgs(call => Task.FromResult((OpStatus.Ok, (PeoplePage?)new PeoplePage(
            default,
            [
                .. members
                    .Where(m => call.ArgAt<PeopleQuery>(0).SignIn != PeopleSignInFilter.NotYetIn || m.MustChangePassword)
                    .Where(m => call.ArgAt<PeopleQuery>(0).AccountIds.Count == 0 || call.ArgAt<PeopleQuery>(0).AccountIds.Contains(m.MemberId))
                    .Select(static m => new PersonRow(Guid.Empty, m.MemberId, m.DisplayName, m.DisplayName, m.Email, "", "", "", "", 0, 0, default, m)),
            ],
            null))));
        _ = session.Roles.ListOrganizationRolesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, new[] { new OrganizationRoleDefinitionWire { Slug = "member", Priority = 100 } })));
        this._factory.Enqueue(session);
        this._session = session;

        AdminSession admin = await PortalPageHarness.SignInAsync(this._factory, s_self, this._time, this._vault).ConfigureAwait(true);
        this._created.Add(admin);
        return admin;
    }

    private sealed class TestNavigation : NavigationManager
    {
        private const string Base = "https://admin.example.com/";

        public TestNavigation() => this.Initialize(Base, Base);

        public void Go(string relative)
        {
            this.Uri = Base + relative;
            this.NotifyLocationChanged(false);
        }

        /// <summary>Asks the page whether it lets a navigation to <paramref name="relative"/> happen.</summary>
        public ValueTask<bool> AllowsAsync(string relative) => this.NotifyLocationChangingAsync(Base + relative, null, false);

        protected override void NavigateToCore(string uri, NavigationOptions options) => this.Go(uri);

        protected override void SetNavigationLockState(bool value)
        {
        }
    }

    /// <summary>Changes one select, and keeps the value it shows and the texts of the table.</summary>
    [SuppressMessage("Usage", "BL0006", Justification = "No public API raises a DOM event on a rendered element.")]
    private sealed class SelectRenderer(IServiceProvider services, ILoggerFactory loggers, string selectId) : Renderer(services, loggers)
    {
        private int _root;
        private ulong _handler;

        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

        public string? Value { get; private set; }

        /// <summary>Gets the rendered page.</summary>
        public IComponent? Page { get; private set; }

        /// <summary>Gets the texts of the page as it stands.</summary>
        public IReadOnlyList<string> Texts
        {
            get
            {
                List<string> texts = [];
                this.Collect(this._root, texts);
                return texts;
            }
        }

        public Task RenderAsync<TComponent>()
            where TComponent : IComponent
        {
            this.Page = this.InstantiateComponent(typeof(TComponent));
            this._root = this.AssignRootComponentId(this.Page);
            return this.RenderRootComponentAsync(this._root);
        }

        public Task ChangeAsync(string value)
            => this.Dispatcher.InvokeAsync(() => this.DispatchEventAsync(this._handler, null, new ChangeEventArgs { Value = value }));

        protected override void HandleException(Exception exception) => ExceptionDispatchInfo.Capture(exception).Throw();

        protected override Task UpdateDisplayAsync(in RenderBatch renderBatch)
        {
            for (int i = 0; i < renderBatch.UpdatedComponents.Count; i++)
            {
                this.Find(renderBatch.UpdatedComponents.Array[i].ComponentId);
            }

            return Task.CompletedTask;
        }

        private void Find(int component)
        {
            ArrayRange<RenderTreeFrame> frames = this.GetCurrentRenderTreeFrames(component);
            for (int i = 0; i < frames.Count; i++)
            {
                if (frames.Array[i].FrameType != RenderTreeFrameType.Element || frames.Array[i].ElementName != "select")
                {
                    continue;
                }

                RenderTreeFrame[] attributes = [.. frames.Array.Skip(i + 1).TakeWhile(static f => f.FrameType == RenderTreeFrameType.Attribute)];
                if (attributes.Any(a => (a.AttributeName == "id") && ((a.AttributeValue as string) == selectId)))
                {
                    this._handler = attributes.Single(static a => a.AttributeName == "onchange").AttributeEventHandlerId;
                    this.Value = attributes.Single(static a => a.AttributeName == "value").AttributeValue as string;
                }
            }
        }

        private void Collect(int component, List<string> texts)
        {
            ArrayRange<RenderTreeFrame> frames = this.GetCurrentRenderTreeFrames(component);
            for (int i = 0; i < frames.Count; i++)
            {
                RenderTreeFrame frame = frames.Array[i];
                if (frame.FrameType == RenderTreeFrameType.Text)
                {
                    texts.Add(frame.TextContent);
                }
                else if (frame.FrameType == RenderTreeFrameType.Component)
                {
                    this.Collect(frame.ComponentId, texts);
                }
            }
        }
    }
}
