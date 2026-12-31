// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Identity.Units;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Web.Components;
using Nx.Web.Pages;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>Drives the real unit members page through connection losses of a real <see cref="AdminSession"/>.</summary>
public sealed class ReconnectingPageTests : IAsyncLifetime
{
    private static readonly Guid s_unit = Guid.CreateVersion7();
    private static readonly Guid s_assigned = Guid.CreateVersion7();
    private static readonly Guid s_candidate = Guid.CreateVersion7();

    private readonly SessionFactoryFake _factory = new();
    private readonly InMemoryVault _vault = new();
    private readonly TimerSignalingTimeProvider _time = new();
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
    public async Task EachReconnect_ReloadsOnce_AndNoneAfterDispose()
    {
        ISocketSession first = this.Enqueue();
        ISocketSession second = this.Enqueue();
        ISocketSession third = this.Enqueue();
        ISocketSession fourth = this.Enqueue();
        AdminSession admin = await this.SignInAsync().ConfigureAwait(true);
        (HtmlRenderer renderer, _, _) = await RenderAsync(admin).ConfigureAwait(true);
        await AssertLoadsAsync(first, 1).ConfigureAwait(true);

        await this.ReconnectAsync(admin, renderer, first).ConfigureAwait(true);
        await AssertLoadsAsync(second, 1).ConfigureAwait(true);

        // A later change while the session stays online is not a reconnect. No public member raises one while signed in.
        _ = typeof(AdminSession).GetMethod("RaiseChanged", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(admin, null);
        await renderer.Dispatcher.InvokeAsync(static () => { }).ConfigureAwait(true);
        await AssertLoadsAsync(second, 1).ConfigureAwait(true);

        await this.ReconnectAsync(admin, renderer, second).ConfigureAwait(true);
        await AssertLoadsAsync(second, 1).ConfigureAwait(true);
        await AssertLoadsAsync(third, 1).ConfigureAwait(true);

        await renderer.DisposeAsync().ConfigureAwait(true);
        await this.ReconnectAsync(admin, renderer: null, third).ConfigureAwait(true);

        await AssertLoadsAsync(third, 1).ConfigureAwait(true);
        await AssertLoadsAsync(fourth, 0).ConfigureAwait(true);
    }

    [Fact]
    public async Task Reconnect_KeepsUnsavedUnitMembers()
    {
        ISocketSession first = this.Enqueue();
        ISocketSession second = this.Enqueue();
        AdminSession admin = await this.SignInAsync().ConfigureAwait(true);
        (HtmlRenderer renderer, UnitMembers page, _) = await RenderAsync(admin).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = renderer.ConfigureAwait(true);
        OrganizationUnitMembersScreen screen = ScreenOf(page);
        await renderer.Dispatcher.InvokeAsync(() => screen.Add(s_candidate)).ConfigureAwait(true);

        await this.ReconnectAsync(admin, renderer, first).ConfigureAwait(true);

        await AssertLoadsAsync(second, 0).ConfigureAwait(true);
        Assert.True(screen.IsDirty);
        Assert.Equal([s_assigned, s_candidate], screen.Assigned.Select(static m => m.MemberId));
    }

    [Fact]
    public async Task Heading_NamesTheUnit_AfterTheMemberRowsAreShown()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        ISocketSession session = this.Enqueue();
        TaskCompletionSource<(OpStatus, IReadOnlyList<AdminMemberSnapshot>)> members = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<(OpStatus, OrganizationUnitWire[])> units = new(TaskCreationOptions.RunContinuationsAsynchronously);
        (OpStatus, IReadOnlyList<AdminMemberSnapshot>) directory = await session.Members.ListMembersForAdminAsync(CancellationToken.None).ConfigureAwait(true);
        _ = session.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(members.Task);
        _ = session.Units.ListOrganizationUnitsAsync(Arg.Any<CancellationToken>()).Returns(units.Task);
        AdminSession admin = await this.SignInAsync().ConfigureAwait(true);
        (HtmlRenderer renderer, UnitMembers page, HtmlRootComponent root) = await RenderAsync(admin).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = renderer.ConfigureAwait(true);
        TaskCompletionSource settled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ScreenOf(page).Changed += () => _ = settled.TrySetResult();

        members.SetResult(directory);
        await settled.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        string pending = await HtmlAsync(renderer, root).ConfigureAwait(true);

        Assert.Contains("an@x.test", pending, StringComparison.Ordinal);
        Assert.Contains("binh@x.test", pending, StringComparison.Ordinal);
        Assert.Contains("<h1>Unit members</h1>", pending, StringComparison.Ordinal);

        units.SetResult((OpStatus.Ok, [new OrganizationUnitWire { UnitId = s_unit, Name = "Lớp 10A" }]));
        await root.QuiescenceTask.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.Contains("<h1>Unit members: Lớp 10A</h1>", await HtmlAsync(renderer, root).ConfigureAwait(true), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reconnect_DoesNotReadTheRoutingSettingsOverWhatIsBeingTyped()
    {
        ISocketSession first = this.Enqueue();
        ISocketSession second = this.Enqueue();
        AdminSession admin = await this.SignInAsync().ConfigureAwait(true);
        (HtmlRenderer renderer, _, _) = await RenderAsync<ChannelRouting>(admin, nameof(ChannelRouting.AccountIdText), s_unit.ToString()).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = renderer.ConfigureAwait(true);
        _ = await first.Routing.Received(1).GetRoutingSettingsAsync(s_unit, Arg.Any<CancellationToken>()).ConfigureAwait(true);

        await this.ReconnectAsync(admin, renderer, first).ConfigureAwait(true);

        _ = await second.Routing.DidNotReceive().GetRoutingSettingsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Reconnect_LeavesTheChannelList_ToTheScreenThatServesTheWholeApp()
    {
        ISocketSession first = this.Enqueue();
        ISocketSession second = this.Enqueue();
        AdminSession admin = await this.SignInAsync().ConfigureAwait(true);
        (HtmlRenderer renderer, _, _) = await RenderAsync<Channels>(admin).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = renderer.ConfigureAwait(true);

        await this.ReconnectAsync(admin, renderer, first).ConfigureAwait(true);

        // The shell attaches the screen to a new connection; a test renders no shell, so nobody asks the new one.
        _ = await second.ChannelAccounts.DidNotReceive().ListChannelAccountsAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Dispose_OfAPageThatReleasesMore_StillUnsubscribesItFromTheSession()
    {
        _ = this.Enqueue();
        AdminSession admin = await this.SignInAsync().ConfigureAwait(true);
        (HtmlRenderer renderer, ChannelRouting page, _) = await RenderAsync<ChannelRouting>(admin, nameof(ChannelRouting.AccountIdText), s_unit.ToString()).ConfigureAwait(true);
        Assert.Contains(page, SessionListeners(admin));

        await renderer.DisposeAsync().ConfigureAwait(true);

        Assert.DoesNotContain(page, SessionListeners(admin));
    }

    [Fact]
    public async Task Dispose_ThatFails_StillTakesTheBusyReportBack()
    {
        _ = this.Enqueue();
        AdminSession admin = await this.SignInAsync().ConfigureAwait(true);
        IJSRuntime js = Substitute.For<IJSRuntime>();
        (HtmlRenderer renderer, FailingPage page, _) = await RenderAsync<FailingPage>(admin, js: js).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = renderer.ConfigureAwait(true);

        _ = Assert.Throws<InvalidOperationException>(page.Dispose);

        object?[] call = Assert.Single(js.ReceivedCalls()).GetArguments();
        Assert.Equal("nxUpdate.setBusy", call[0]);
        Assert.Equal(["failing", false], (object?[])call[1]!);
        page.Fails = false;
    }

    private static List<object?> SessionListeners(AdminSession admin)
        => [.. ((Delegate?)typeof(AdminSession).GetField(nameof(AdminSession.Changed), BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(admin))?
            .GetInvocationList().Select(static d => d.Target) ?? []];

    private static OrganizationUnitMembersScreen ScreenOf(UnitMembers page)
        => Assert.IsType<OrganizationUnitMembersScreen>(
            typeof(UnitMembers).GetField("_screen", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(page));

    private static Task<string> HtmlAsync(HtmlRenderer renderer, HtmlRootComponent root)
        => renderer.Dispatcher.InvokeAsync(() => WebUtility.HtmlDecode(root.ToHtmlString()));

    private static async Task AssertLoadsAsync(ISocketSession session, int count)
        => _ = await session.Units.Received(count).ListOrganizationUnitMembersAsync(s_unit, Arg.Any<CancellationToken>()).ConfigureAwait(true);

    private static Task<(HtmlRenderer Renderer, UnitMembers Page, HtmlRootComponent Root)> RenderAsync(AdminSession admin)
        => RenderAsync<UnitMembers>(admin, nameof(UnitMembers.UnitId), s_unit);

    private static async Task<(HtmlRenderer Renderer, TPage Page, HtmlRootComponent Root)> RenderAsync<TPage>(
        AdminSession admin, string? parameter = null, object? value = null, IJSRuntime? js = null)
        where TPage : IComponent, new()
    {
        CapturingActivator activator = new();
        Assembly portal = typeof(UnitMembers).Assembly;
        ServiceCollection services = new();
        _ = services.AddSingleton(new PageFolds());
        _ = services.AddLogging();
        _ = services.AddLocalization(static options => options.ResourcesPath = "Resources");
        _ = services.AddSingleton(admin);
        _ = services.AddSingleton<TimeProvider>(new FakeTimeProvider());
        _ = services.AddSingleton(js ?? Substitute.For<IJSRuntime>());
        _ = services.AddSingleton<IComponentActivator>(activator);
        _ = services.AddSingleton<NavigationManager>(new FixedNavigation());
        _ = services.AddSingleton(_ => new StaffReminderWatch(() => admin.StaffRecords, admin.Can, () => admin.IsOrganizationAdmin, new FakeTimeProvider()));
        _ = services.AddSingleton(_ => new ChannelAccountsScreen(() => admin.ChannelAccounts, admin.Can, new FakeTimeProvider()));
        // The page's browser services are internal to the portal; the container can still build them.
        _ = services.AddSingleton(portal.GetType("Nx.Web.Services.UpdateBridge", throwOnError: true)!);
        _ = services.AddSingleton(portal.GetType("Nx.Web.Services.ToastService", throwOnError: true)!);
        ServiceProvider provider = services.BuildServiceProvider();
        HtmlRenderer renderer = new(provider, provider.GetRequiredService<ILoggerFactory>());
        ParameterView parameters = parameter is null
            ? ParameterView.Empty
            : ParameterView.FromDictionary(new Dictionary<string, object?> { [parameter] = value });
        // Begin, not Render: a test reads the page while a request of its first load is still pending.
        HtmlRootComponent root = await renderer.Dispatcher.InvokeAsync(() => renderer.BeginRenderingComponent<TPage>(parameters)).ConfigureAwait(true);
        return (renderer, Assert.Single(activator.Created.FindAll(static c => c is TPage).ConvertAll(static c => (TPage)c)), root);
    }

    private ISocketSession Enqueue()
    {
        ISocketSession session = SessionFactoryFake.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_rotated", Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "Owner", ["*"])));
        _ = session.Units.ListOrganizationUnitMembersAsync(s_unit, Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, new[] { s_assigned }));
        IReadOnlyList<AdminMemberSnapshot> directory =
        [
            new(s_assigned, "An", "an@x.test", MemberStatus.Active, false, [], 0, 0, 0),
            new(s_candidate, "Binh", "binh@x.test", MemberStatus.Active, false, [], 0, 0, 0),
        ];
        _ = session.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns((OpStatus.Ok, directory));
        this._factory.Enqueue(session);
        return session;
    }

    private async Task<AdminSession> SignInAsync()
    {
        this._vault.Local = new VaultEntry("nxs_stored", "acme", Guid.CreateVersion7().ToString(), "Owner");
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = new string('a', 64), OrganizationSlug = "acme" };
        AdminSession admin = new(
            options, "admin.example.com", this._factory, this._vault, new RecordingLock(), this._time, InMemoryServerKeyStore.ConfiguredTrust(options));
        this._created.Add(admin);
        await admin.StartAsync().ConfigureAwait(true);
        Assert.Equal(AdminState.SignedIn, admin.State);
        return admin;
    }

    /// <summary>Drops <paramref name="current"/> and returns once the session is restored and the page has handled it.</summary>
    private async Task ReconnectAsync(AdminSession admin, HtmlRenderer? renderer, ISocketSession current)
    {
        // The monitor's timer exists before time may pass.
        await this._time.WaitForTimerAsync().ConfigureAwait(true);
        TaskCompletionSource restored = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool lost = false;
        void OnChanged()
        {
            lost |= admin.IsOffline;
            if (lost && !admin.IsOffline)
            {
                _ = restored.TrySetResult();
            }
        }

        admin.Changed += OnChanged;
        _ = current.IsNegotiated.Returns(false);
        this._time.Advance(TimeSpan.FromSeconds(3));
        await restored.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        admin.Changed -= OnChanged;

        // The page queued its reload before the handler above ran; an empty work item runs after it.
        if (renderer is not null)
        {
            await renderer.Dispatcher.InvokeAsync(static () => { }).ConfigureAwait(true);
        }
    }

    private sealed class FailingPage : ReconnectingPage
    {
        public bool Fails { get; set; } = true;

        protected override string BusyKey => "failing";

        protected override Task ReloadAsync() => Task.CompletedTask;

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (this.Fails)
            {
                throw new InvalidOperationException("The release failed.");
            }
        }
    }

    private sealed class FixedNavigation : NavigationManager
    {
        public FixedNavigation() => this.Initialize("https://admin.example.com/", "https://admin.example.com/channels");
    }

    private sealed class CapturingActivator : IComponentActivator
    {
        public List<IComponent> Created { get; } = [];

        public IComponent CreateInstance([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] Type componentType)
        {
            IComponent component = (IComponent)Activator.CreateInstance(componentType)!;
            this.Created.Add(component);
            return component;
        }
    }

    private sealed class TimerSignalingTimeProvider : FakeTimeProvider
    {
        private readonly Channel<ITimer> _timers = Channel.CreateUnbounded<ITimer>();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = base.CreateTimer(callback, state, dueTime, period);
            _ = this._timers.Writer.TryWrite(timer);
            return timer;
        }

        public async Task WaitForTimerAsync()
            => _ = await this._timers.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
    }
}
