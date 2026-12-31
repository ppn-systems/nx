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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Socket.Omnichannel;
using Nx.Web.Components;
using Nx.Web.Pages;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

// The test needs a renderer that runs the after-render step, which HtmlRenderer leaves out.
#pragma warning disable BL0006

namespace Nx.Web.Tests;

/// <summary>
/// Renders every page that reports unfinished work, gives it such work, and leaves it: a silent update waits while the
/// page is open and busy, and no longer once it is gone. Unlike <c>HtmlRenderer</c> this renderer runs
/// <c>OnAfterRenderAsync</c>, where the report is made.
/// </summary>
public sealed class PageBusyTests : IAsyncLifetime
{
    private static readonly Guid s_id = Guid.CreateVersion7();

    // How each page is given unfinished work. A new page with a key needs a row here.
    private static readonly Dictionary<Type, Action<object, Fixture>> s_work = new()
    {
        [typeof(Announcements)] = static (page, _) => Field<AnnouncementsScreen>(page, "_screen").OpenCreate(),
        [typeof(CustomerBookView)] = static (page, _) => Field<CustomerAddScreen>(page, "_add").Open(),
        [typeof(CustomerDetailsCard)] = static (page, _) => Occupy(Field<CustomerDetailsScreen>(page, "_screen")),
        [typeof(Availability)] = static (page, _) => Occupy(Field<AvailabilityScreen>(page, "_screen")),
        [typeof(Customers)] = static (page, _) => Occupy(Field<CustomerListScreen>(page, "_screen")),
        [typeof(CustomerRecord)] = static (page, _) => Occupy(Field<CustomerRecordScreen>(page, "_screen")),
        [typeof(ChannelRouting)] = static (page, _) => Field<RoutingScreen>(page, "_screen").Mode = RoutingMode.RoundRobin,
        [typeof(Channels)] = static (_, fixture) => fixture.Accounts.QrLogin.Open(ChannelKind.ZaloPersonal, Guid.Empty, string.Empty),
        [typeof(DealStages)] = static (page, _) => Field<DealStagesScreen>(page, "_screen").OpenCreate(),
        [typeof(DataRequests)] = static (page, _) => Field<DataRequestsScreen>(page, "_screen").GroupSender.Open([]),
        [typeof(MemberAccountView)] = static (page, _) => Field<MemberPageScreen>(page, "_page").OpenEndAll(),
        [typeof(Members)] = static (page, _) => Field<MembersScreen>(page, "_screen").Provision.Open(),
        [typeof(Proxies)] = static (page, _) => Field<EgressProxiesScreen>(page, "_screen").OpenCreate(),
        [typeof(QuickReplies)] = static (page, _) => Field<QuickRepliesScreen>(page, "_screen").OpenCreate(),
        [typeof(RoleSheet)] = static (page, _) =>
        {
            Field<RolesScreen>(page, "_screen").OpenCreate();
            Field<RolesScreen>(page, "_screen").SetName("Ca toi");
        },
        [typeof(Roles)] = static (page, _) => Field<RolesScreen>(page, "_screen").RequestDelete(new OrganizationRoleDefinitionWire { Slug = "ca-toi" }),
        [typeof(Rooms)] = static (page, _) => Field<RoomsScreen>(page, "_screen").Ask(new RoomAction(RoomActionKind.Close, Guid.Empty, "Phong")),
        [typeof(Sessions)] = static (page, _) => Field<SessionsScreen>(page, "_screen").RequestRevoke(new DeviceSessionSnapshot(s_id, "Phone", 1, 2, false)),
        [typeof(Settings)] = static (page, _) => SetField(page, "_name", "Truong moi"),
        [typeof(PersonPage)] = static (page, _) => Field<StaffRecordScreen>(page, "_screen").EditPersonal(),
        [typeof(Storage)] = static (page, _) => Field<StorageScreen>(page, "_screen").LimitInput = "5",
        [typeof(Tags)] = static (page, _) => Field<TagsScreen>(page, "_screen").OpenCreate(),
        [typeof(Tasks)] = static (page, _) => SetField(page, "_moving", Guid.CreateVersion7()),
        [typeof(UnitMembers)] = static (page, _) => Field<OrganizationUnitMembersScreen>(page, "_screen").Add(Guid.CreateVersion7()),
        [typeof(Units)] = static (page, _) => Field<OrganizationUnitsScreen>(page, "_screen").OpenCreate(),
    };

    private readonly SessionFactoryFake _factory = new();
    private readonly InMemoryVault _vault = new();
    private readonly List<AdminSession> _created = [];

    public static TheoryData<Type> KeyedPages => [.. s_work.Keys.OrderBy(static t => t.Name, StringComparer.Ordinal)];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (AdminSession admin in this._created)
        {
            await admin.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public void EveryPageWithAKey_IsCovered_AndNoKeyIsSharedOrLeftWithoutACondition()
    {
        Type[] pages = [.. PortalTypes().Where(static t => t.IsSubclassOf(typeof(ReconnectingPage)) && !t.IsAbstract)];
        Type[] keyed = [.. pages.Where(static t => KeyOf(t) is not null)];

        Assert.Equal(s_work.Keys.OrderBy(static t => t.Name, StringComparer.Ordinal), keyed.OrderBy(static t => t.Name, StringComparer.Ordinal));
        Assert.Equal(keyed.Length, keyed.Select(KeyOf).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(keyed, pages.Where(static t => t.GetProperty("HasUnfinishedWork", Members)!.DeclaringType == t));
    }

    [Fact]
    public void NoComponent_ReportsToTheUpdateBridgeByHand()
    {
        Type bridge = Bridge();
        string[] injecting =
        [
            .. PortalTypes()
                .Where(t => t.GetProperties(Members | BindingFlags.DeclaredOnly).Any(p => p.PropertyType == bridge))
                .Select(static t => t.Name),
        ];

        Assert.Equal([nameof(ReconnectingPage)], injecting);
    }

    [Theory]
    [MemberData(nameof(KeyedPages))]
    public async Task LeavingABusyPage_NoLongerHoldsBackAnUpdate(Type page)
    {
        ArgumentNullException.ThrowIfNull(page);
        Fixture fixture = await this.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = fixture.ConfigureAwait(true);
        object component = await fixture.Renderer.ShowAsync(page, Parameters(page)).ConfigureAwait(true);
        string key = KeyOf(page)!;
        Assert.DoesNotContain((key, true), fixture.Js.Reports);

        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
        {
            s_work[page](component, fixture);
            Render(component);
        }).ConfigureAwait(true);
        Assert.Equal((key, true), fixture.Js.Reports[^1]);

        await fixture.Renderer.DisposeAsync().ConfigureAwait(true);

        Assert.Equal((key, false), fixture.Js.Reports[^1]);
        fixture.Renderer.ThrowIfFailed();
    }

    [Fact]
    public async Task APipelineBeingWritten_HoldsBackAnUpdate()
    {
        Fixture fixture = await this.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = fixture.ConfigureAwait(true);
        object component = await fixture.Renderer.ShowAsync(typeof(DealStages), ParameterView.Empty).ConfigureAwait(true);

        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
        {
            Field<DealStagesScreen>(component, "_screen").OpenCreatePipeline();
            Render(component);
        }).ConfigureAwait(true);

        Assert.Equal((KeyOf(typeof(DealStages))!, true), fixture.Js.Reports[^1]);
    }

    [Fact]
    public async Task LeavingTheChannelsPage_ClosesItsLoginDialogs()
    {
        Fixture fixture = await this.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = fixture.ConfigureAwait(true);
        _ = await fixture.Renderer.ShowAsync(typeof(Channels), ParameterView.Empty).ConfigureAwait(true);
        await fixture.Renderer.Dispatcher.InvokeAsync(() =>
        {
            fixture.Accounts.QrLogin.Open(ChannelKind.ZaloPersonal, Guid.Empty, string.Empty);
            fixture.Accounts.TokenConnect.OpenNew(ChannelKind.FacebookPage);
        }).ConfigureAwait(true);
        Assert.True(fixture.Accounts.QrLogin.IsOpen);
        Assert.True(fixture.Accounts.TokenConnect.IsOpen);

        await fixture.Renderer.DisposeAsync().ConfigureAwait(true);

        Assert.False(fixture.Accounts.QrLogin.IsOpen);
        Assert.False(fixture.Accounts.TokenConnect.IsOpen);
    }

    [Fact]
    public async Task LeavingTheRoutingPage_EndsItsSubscription()
    {
        IDisposable subscription = Substitute.For<IDisposable>();
        Fixture fixture = await this.OpenAsync(session => session.Routing.SubscribeRoutingSettingsChanged(Arg.Any<Action<Guid>>()).Returns(subscription))
            .ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = fixture.ConfigureAwait(true);
        _ = await fixture.Renderer.ShowAsync(typeof(ChannelRouting), Parameters(typeof(ChannelRouting))).ConfigureAwait(true);
        subscription.DidNotReceive().Dispose();

        await fixture.Renderer.DisposeAsync().ConfigureAwait(true);

        subscription.Received(1).Dispose();
    }

    [Fact]
    public async Task APageThatKeepsTheSessionSubscription_StillTakesItsBusyReportBack()
    {
        Fixture fixture = await this.OpenAsync().ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = fixture.ConfigureAwait(true);
        _ = await fixture.Renderer.ShowAsync<Careless>().ConfigureAwait(true);
        Assert.Equal(("careless", true), Assert.Single(fixture.Js.Reports));

        await fixture.Renderer.DisposeAsync().ConfigureAwait(true);

        Assert.Equal(("careless", false), fixture.Js.Reports[^1]);
    }

    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static Type[] PortalTypes() => typeof(Tags).Assembly.GetTypes();

    private static Type Bridge() => typeof(Tags).Assembly.GetType("Nx.Web.Services.UpdateBridge", throwOnError: true)!;

    private static string? KeyOf(Type page)
        => (string?)page.GetProperty("BusyKey", Members)!.GetValue(Activator.CreateInstance(page));

    private static T Field<T>(object page, string name)
        => Assert.IsType<T>(page.GetType().GetField(name, Members)!.GetValue(page));

    private static void SetField(object page, string name, object value) => page.GetType().GetField(name, Members)!.SetValue(page, value);

    private static void Render(object page) => _ = typeof(ComponentBase).GetMethod("StateHasChanged", Members)!.Invoke(page, null);

    // A command that never answers: the only unfinished work of a screen without a form.
    private static void Occupy(object screen)
    {
        object command = screen.GetType().GetField("_command", Members)!.GetValue(screen)!;
        MethodInfo run = command.GetType().GetMethod("RunAsync", Members)!;
        object?[] arguments = [.. run.GetParameters().Select(static p => (object?)null)];
        arguments[0] = new Func<Task<OpStatus>>(static () => new TaskCompletionSource<OpStatus>().Task);
        arguments[1] = new Action<string?>(static _ => { });
        arguments[2] = CancellationToken.None;
        _ = run.Invoke(command, arguments);
    }

    private static ParameterView Parameters(Type page)
    {
        Dictionary<string, object?> values = [];
        if (page == typeof(UnitMembers))
        {
            values[nameof(UnitMembers.UnitId)] = s_id;
        }
        else if (page == typeof(MemberAccountView))
        {
            values[nameof(MemberAccountView.MemberId)] = s_id;
        }
        else if (page == typeof(PersonPage))
        {
            values[nameof(PersonPage.RecordId)] = s_id;
        }
        else if (page == typeof(CustomerRecord))
        {
            values[nameof(CustomerRecord.ContactId)] = s_id;
        }
        else if (page == typeof(CustomerDetailsCard))
        {
            values[nameof(CustomerDetailsCard.ContactId)] = s_id;
        }
        else if (page == typeof(ChannelRouting))
        {
            values[nameof(ChannelRouting.AccountIdText)] = s_id.ToString();
        }

        return ParameterView.FromDictionary(values);
    }

    private async Task<Fixture> OpenAsync(Action<ISocketSession>? arrange = null)
    {
        ISocketSession session = SessionFactoryFake.NewSession();
        arrange?.Invoke(session);
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_rotated", Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "Owner", ["*"])));
        _ = session.Routing.GetRoutingSettingsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GetRoutingSettingsOutcome(OpStatus.Ok, new RoutingSettingsSnapshot { ChannelAccountId = s_id, Agents = [] })));
        IReadOnlyList<AdminMemberSnapshot> members = [new(s_id, "An", "an@acme.test", MemberStatus.Active, false, [], 0, 1, 1)];
        _ = session.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, members)));
        IReadOnlyList<DeviceSessionSnapshot> devices = [new(Guid.CreateVersion7(), "Phone", 1, 2, false)];
        _ = session.DeviceSessions.ListMemberDeviceSessionsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, devices)));
        _ = session.Roles.ListOrganizationRolesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, Array.Empty<OrganizationRoleDefinitionWire>())));
        StaffRecordSnapshot record = new(
            s_id, 1, default, Guid.Empty, string.Empty, false, false, new StaffPersonal("An"), new StaffPapers(default, false, 0, string.Empty, 0), new StaffWork(),
            new StaffPayInsurance(default, 0, false, string.Empty, false), new StaffLeaving(),
            [], [], [], [], default);
        _ = session.StaffRecords.GetAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, (StaffRecordSnapshot?)record)));
        _ = session.CustomerBook.GetDetailsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new CustomerDetailsOutcome(OpStatus.Ok, new CustomerDetailsSnapshot(0, 0, 0, 0, string.Empty, default))));
        _ = session.CustomerBook.ListAsync(Arg.Any<CustomerBookFilter>(), Arg.Any<CustomerBookPageKey?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new CustomerBookOutcome(OpStatus.Ok, [], null, 0, false)));
        this._factory.Enqueue(session);
        this._vault.Local = new VaultEntry("nxs_stored", "acme", Guid.CreateVersion7().ToString(), "Owner");
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = new string('a', 64), OrganizationSlug = "acme" };
        FakeTimeProvider time = new();
        AdminSession admin = new(
            options, "admin.example.com", this._factory, this._vault, new RecordingLock(), time, InMemoryServerKeyStore.ConfiguredTrust(options));
        this._created.Add(admin);
        await admin.StartAsync().ConfigureAwait(true);
        Assert.Equal(AdminState.SignedIn, admin.State);
        return new Fixture(admin, time);
    }

    /// <summary>A page whose override keeps what the base would release.</summary>
    private sealed class Careless : ReconnectingPage
    {
        protected override string BusyKey => "careless";

        protected override bool HasUnfinishedWork => true;

        protected override Task ReloadAsync() => Task.CompletedTask;

        [SuppressMessage("Usage", "CA2215", Justification = "The mistake under test.")]
        protected override void Dispose(bool disposing)
        {
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;

        public Fixture(AdminSession admin, TimeProvider time)
        {
            this.Accounts = new ChannelAccountsScreen(() => admin.ChannelAccounts, admin.Can, time);
            ServiceCollection services = new();
            _ = services.AddLogging();
            _ = services.AddLocalization();
            _ = services.AddSingleton(admin);
            _ = services.AddSingleton(time);
            _ = services.AddSingleton<IJSRuntime>(this.Js);
            _ = services.AddSingleton<NavigationManager>(new FixedNavigation());
            _ = services.AddSingleton(_ => new StaffReminderWatch(() => admin.StaffRecords, admin.Can, () => admin.IsOrganizationAdmin, time));
            _ = services.AddSingleton(this.Accounts);
            _ = services.AddSingleton<CrmViewState>();
            _ = services.AddSingleton(new PageFolds());
            _ = services.AddSingleton(Substitute.For<IFileTransfer>());
            _ = services.AddPortraits();
            _ = services.AddSingleton(new StorageOptions());
            _ = services.AddSingleton(Bridge());
            _ = services.AddSingleton(typeof(Tags).Assembly.GetType("Nx.Web.Services.ToastService", throwOnError: true)!);
            _ = services.AddSingleton(typeof(Tags).Assembly.GetType("Nx.Web.Services.FileSaver", throwOnError: true)!);
            this._provider = services.BuildServiceProvider();
            this.Renderer = new PageRenderer(this._provider);
        }

        public ChannelAccountsScreen Accounts { get; }

        public RecordingJs Js { get; } = new();

        public PageRenderer Renderer { get; }

        public async ValueTask DisposeAsync()
        {
            await this.Renderer.DisposeAsync().ConfigureAwait(false);
            this.Accounts.Dispose();
            await this._provider.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class RecordingJs : IJSRuntime
    {
        public List<(string Key, bool Busy)> Reports { get; } = [];

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            if (identifier == "nxUpdate.setBusy")
            {
                this.Reports.Add(((string)args![0]!, (bool)args[1]!));
            }

            return ValueTask.FromResult<TValue>(default!);
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
            => this.InvokeAsync<TValue>(identifier, args);
    }

    private sealed class PageRenderer(IServiceProvider services) : Renderer(services, NullLoggerFactory.Instance)
    {
        private Exception? _failure;

        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

        public Task<object> ShowAsync(Type page, ParameterView parameters)
            => this.Dispatcher.InvokeAsync(async () =>
            {
                IComponent component = this.InstantiateComponent(page);
                await this.RenderRootComponentAsync(this.AssignRootComponentId(component), parameters).ConfigureAwait(true);
                this.ThrowIfFailed();
                return (object)component;
            });

        public Task<object> ShowAsync<TPage>()
            where TPage : IComponent, new()
            => this.ShowAsync(typeof(TPage), ParameterView.Empty);

        public void ThrowIfFailed()
        {
            if (this._failure is not null)
            {
                ExceptionDispatchInfo.Throw(this._failure);
            }
        }

        protected override void HandleException(Exception exception) => this._failure ??= exception;

        protected override Task UpdateDisplayAsync(in RenderBatch renderBatch) => Task.CompletedTask;
    }

    private sealed class FixedNavigation : NavigationManager
    {
        public FixedNavigation() => this.Initialize("https://admin.example.com/", "https://admin.example.com/members");

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
        }

        protected override void SetNavigationLockState(bool value)
        {
        }
    }
}
