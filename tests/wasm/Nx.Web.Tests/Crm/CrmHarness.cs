// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Socket.Identity.Sessions;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Contacts;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Customers;
using Nx.Web.Pages.Omnichannel;
using Nx.Web.Tests.FileLibrary;
using Nx.Web.Tests.People;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Abstractions;
using Nx.Web.ViewModels.Screens.Crm;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Nx.Web.ViewModels.Screens.StaffRecords;
using Nx.Web.ViewModels.Session;
using Xunit;
using static Nx.Web.Tests.Crm.FakeDealStages;

namespace Nx.Web.Tests.Crm;

/// <summary>
/// A signed-in portal over substitute socket clients that hold a few customers, and the real pages rendered on it.
/// Without resources a text is its key.
/// </summary>
[SuppressMessage("Usage", "BL0006", Justification = "DomRenderer is a renderer; disposing it names that type.")]
public abstract class CrmHarness : IAsyncLifetime
{
    internal static readonly string[] Reader = [AdminPermissions.ConversationRead];
    internal static readonly string[] Handler = [AdminPermissions.ConversationRead, AdminPermissions.ConversationHandle];
    internal static readonly string[] Lead =
        [AdminPermissions.ConversationRead, AdminPermissions.ConversationHandle, AdminPermissions.ConversationAssign, AdminPermissions.MemberRead];

    internal static readonly Guid Me = CrmData.Me;
    internal static readonly Guid Colleague = CrmData.Colleague;

    private readonly FakeSocketSessionFactory _factory = new();
    private readonly InMemoryVault _vault = new();
    private readonly List<AdminSession> _created = [];
    private readonly List<IAsyncDisposable> _scopes = [];
    private readonly List<ChannelAccountsScreen> _channels = [];
    private readonly List<StaffReminderWatch> _reminders = [];

    internal InMemoryVault Vault => this._vault;

    /// <summary>Gets or sets a value indicating whether the next sign-in has an administrator's rank.</summary>
    internal bool SignsInAsAdmin { get; set; }

    /// <summary>The clock: noon of a weekday, so that "today" has hours before and after.</summary>
    internal FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero));

    internal CrmJs Js { get; } = new();

    internal CrmNavigation Navigation { get; private set; } = new("customers");

    internal ServiceProvider Provider { get; private set; } = default!;

    internal AdminSession Admin { get; private set; } = default!;

    internal CrmData Data { get; private set; } = default!;

    internal ISocketSession Session { get; private set; } = default!;

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (IAsyncDisposable scope in this._scopes)
        {
            await scope.DisposeAsync().ConfigureAwait(false);
        }

        this._channels.ForEach(static screen => screen.Dispose());
        this._reminders.ForEach(static watch => watch.Dispose());
        foreach (AdminSession admin in this._created)
        {
            await admin.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Signs in with <paramref name="permissions"/> and renders <typeparamref name="TPage"/> at <paramref name="address"/>.</summary>
    internal async Task<DomRenderer> ShowAsync<TPage>(
        string[] permissions, string address = "customers", Action<CrmData>? arrange = null, Dictionary<string, object?>? parameters = null)
        where TPage : IComponent
    {
        await this.SignInAsync(permissions, address, arrange).ConfigureAwait(true);
        return await this.RenderAsync<TPage>(parameters).ConfigureAwait(true);
    }

    /// <summary>Renders one more page over the session signed in.</summary>
    internal async Task<DomRenderer> RenderAsync<TPage>(Dictionary<string, object?>? parameters = null)
        where TPage : IComponent
    {
        DomRenderer page = new(this.Provider, this.Js);
        this._scopes.Insert(0, page);
        await page.ShowAsync<TPage>(parameters ?? []).ConfigureAwait(true);
        return page;
    }

    internal async Task SignInAsync(string[] permissions, string address = "customers", Action<CrmData>? arrange = null)
    {
        ISocketSession session = this.NewSession(permissions);
        this.Session = session;
        this.Data = new CrmData(session, this.Time);
        arrange?.Invoke(this.Data);
        this._factory.Enqueue(session);

        // The shell starts the session once more when it is first shown.
        this._factory.Enqueue(session);
        this._vault.Local = new VaultEntry("nxs_stored", "acme", Guid.CreateVersion7().ToString(), "Owner");
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = new string('a', 64), OrganizationSlug = "acme" };
        this.Admin = new AdminSession(
            options, "admin.example.com", this._factory, this._vault, new RecordingLock(), this.Time, InMemoryServerKeyStore.ConfiguredTrust(options));
        this._created.Add(this.Admin);
        await this.Admin.StartAsync().ConfigureAwait(true);
        Assert.Equal(AdminState.SignedIn, this.Admin.State);
        this.Navigation = new CrmNavigation(address);
        this.Provider = this.Services();
        this._scopes.Add(this.Provider);
    }

    /// <summary>Whether pages are shown with the Vietnamese or English texts rather than with their keys.</summary>
    internal bool Translated { get; set; }

    internal IReadOnlyList<string> Toasts
    {
        get
        {
            object toasts = this.Provider.GetRequiredService(typeof(Tags).Assembly.GetType("Nx.Web.Services.ToastService", throwOnError: true)!);
            object items = toasts.GetType().GetProperty("Items")!.GetValue(toasts)!;
            return [.. ((IEnumerable<object>)items).Select(static toast => (string)toast.GetType().GetProperty("Key")!.GetValue(toast)!)];
        }
    }

    /// <summary>Gets or sets the script's side of a transfer and where files go. Set before signing in.</summary>
    internal IFileTransfer Transfer { get; set; } = Substitute.For<IFileTransfer>();

    internal StorageOptions Storage { get; set; } = new();

    internal FakePortraitScript Portraits { get; } = new();

    internal PageFolds Folds { get; } = new();

    internal FakeLibraryScript LibraryScript { get; } = new();

    private ISocketSession NewSession(string[] permissions)
    {
        ISocketSession session = FakeSocketSessionFactory.NewSession();
        _ = session.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_rotated", Guid.CreateVersion7(), Me, Guid.CreateVersion7(), "Owner", permissions, IsOrganizationAdmin: this.SignsInAsAdmin)));
        return session;
    }

    private ServiceProvider Services()
    {
        Assembly portal = typeof(Tags).Assembly;
        ServiceCollection services = new();
        _ = services.AddLogging();
        _ = services.AddLocalization(options => options.ResourcesPath = this.Translated ? "Resources" : string.Empty);
        _ = services.AddSingleton(this.Admin);
        _ = services.AddSingleton<TimeProvider>(this.Time);
        _ = services.AddSingleton<IJSRuntime>(this.Js);
        _ = services.AddSingleton<NavigationManager>(this.Navigation);
        _ = services.AddSingleton<INavigationInterception>(this.Navigation);
        _ = services.AddSingleton<CrmViewState>();
        this.Folds.Watch(this.Admin);
        _ = services.AddSingleton(this.Folds);
        _ = services.AddSingleton(this.Transfer);
        _ = services.AddSingleton(this.Storage);
        _ = services.AddPortraits(this.Portraits);
        _ = services.AddLibrary(this.LibraryScript);
        ChannelAccountsScreen channels = new(() => this.Admin.ChannelAccounts, this.Admin.Can, this.Time);
        this._channels.Add(channels);
        _ = services.AddSingleton(channels);
        StaffReminderWatch reminders = StaffReminderWatch.For(this.Admin, this.Time);
        this._reminders.Add(reminders);
        _ = services.AddSingleton(reminders);
        _ = services.AddSingleton(portal.GetType("Nx.Web.Services.UpdateBridge", throwOnError: true)!);
        _ = services.AddSingleton(portal.GetType("Nx.Web.Services.ToastService", throwOnError: true)!);
        _ = services.AddSingleton(portal.GetType("Nx.Web.Services.FileSaver", throwOnError: true)!);
        _ = services.AddSingleton(portal.GetType("Nx.Web.Services.PortalBrand", throwOnError: true)!);
        return services.BuildServiceProvider();
    }
}

/// <summary>Navigation that moves like the browser's: the address changes and the pages are told.</summary>
internal sealed class CrmNavigation : NavigationManager, INavigationInterception
{
    private const string Base = "https://admin.example.com/";

    public CrmNavigation(string address) => this.Initialize(Base, Base + address);

    public List<string> Visited { get; } = [];

    public void Go(string address) => this.NavigateTo(address);

    public Task EnableNavigationInterceptionAsync() => Task.CompletedTask;

    protected override void NavigateToCore(string uri, NavigationOptions options)
    {
        this.Visited.Add(uri);
        this.Uri = this.ToAbsoluteUri(uri).ToString();
        this.NotifyLocationChanged(false);
    }

    protected override void SetNavigationLockState(bool value)
    {
    }
}

/// <summary>Records every call into the browser, so that a test can look for a customer in what was sent.</summary>
internal sealed class CrmJs : IJSRuntime
{
    public List<(string Identifier, string Arguments)> Calls { get; } = [];

    public List<string> Focused { get; } = [];

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
    {
        this.Calls.Add((identifier, string.Join('|', args ?? [])));
        if (identifier.EndsWith(".focus", StringComparison.Ordinal))
        {
            this.Focused.Add(((ElementReference)args![0]!).Id);
        }

        return ValueTask.FromResult<TValue>(default!);
    }

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
        => this.InvokeAsync<TValue>(identifier, args);
}

/// <summary>What the server would answer, and what it was asked and told.</summary>
internal sealed class CrmData
{
    public const string Phone = "0912345123";
    public static readonly Guid Me = Guid.CreateVersion7();
    public static readonly Guid Colleague = Guid.CreateVersion7();

    public CrmData(ISocketSession session, TimeProvider time)
    {
        this.Now = time.GetUtcNow().ToUnixTimeMilliseconds();
        this.Customers = session.Customers;
        this.Deals = session.Deals;
        this.FollowUps = session.FollowUps;
        this.Contacts = session.ChannelContacts;
        this.Conversations = session.Conversations;
        this.Tags = session.Tags;
        this.Members = session.Members;
        this.Stages = new FakeDealStages(this.Deals, New, Advise, Quote, Old) { Time = (FakeTimeProvider)time };
        _ = session.Roles.SubscribeMemberPermissionsChanged(Arg.Do<Action<string[]>>(cb => this.PushPermissions = cb))
            .Returns(Substitute.For<IDisposable>());

        this.An = this.Row("Khách An", New, this.FollowUpOf(Me, -60 * 60_000L, FollowUpKind.Call, "gọi lại buổi sáng"));
        this.Binh = this.Row("Khách Bình", Advise, this.FollowUpOf(Colleague, 60 * 60_000L, FollowUpKind.Meet, string.Empty));
        this.Chi = this.Row("Khách Chi", null, this.FollowUpOf(Me, 3 * 24 * 60 * 60_000L, FollowUpKind.Message, string.Empty));
        this.Rows = [this.An, this.Binh, this.Chi];

        _ = this.Customers.ListCustomersAsync(default!, default, default).ReturnsForAnyArgs(
            call => Task.FromResult(this.Page(call.ArgAt<CustomerListQuery>(0))));
        _ = session.CustomerBook.GetDetailsAsync(default, default).ReturnsForAnyArgs(
            Task.FromResult(new CustomerDetailsOutcome(OpStatus.Ok, new CustomerDetailsSnapshot(0, 0, 0, 0, string.Empty, default))));
        _ = this.Customers.ListClosedDealsAsync(default!, default, default).ReturnsForAnyArgs(
            call => Task.FromResult(this.ClosedPage(call.ArgAt<ClosedDealQuery>(0))));
        _ = this.Customers.GetCustomerTotalsAsync(default, default, default, default).ReturnsForAnyArgs(
            _ => Task.FromResult(new CustomerTotalsOutcome(
                OpStatus.Ok, 3, 1, 1, 0, [new CustomerStageTotalSnapshot(New.StageId, 4, 1_500_000), new CustomerStageTotalSnapshot(Advise.StageId, 1, 0)], 0, 0, 0)));

        _ = this.Deals.SubscribeDealChanged(Arg.Do<Action<DealSnapshot>>(cb => this.PushDeal = cb)).Returns(this.DealSubscription);
        _ = this.FollowUps.SubscribeFollowUpChanged(Arg.Do<Action<FollowUpChange>>(cb => this.PushTask = cb)).Returns(this.TaskSubscription);
        _ = this.Contacts.SubscribeChannelContactChanged(Arg.Do<Action<ChannelContactSnapshot>>(cb => this.PushContact = cb))
            .Returns(Substitute.For<IDisposable>());

        _ = this.Deals.MoveDealStageAsync(default, default, default, default).ReturnsForAnyArgs(
            call => Task.FromResult(new DealWriteOutcome(OpStatus.Ok, this.Moved(call.ArgAt<Guid>(0), call.ArgAt<Guid>(2)))));
        _ = this.FollowUps.FinishFollowUpAsync(default, default, default, default).ReturnsForAnyArgs(Task.FromResult(new FollowUpOutcome(OpStatus.Ok, null)));
        _ = this.FollowUps.SetFollowUpAsync(default, default!, default).ReturnsForAnyArgs(Task.FromResult(new FollowUpOutcome(OpStatus.Ok, this.An.FollowUp)));
        _ = this.FollowUps.CancelFollowUpAsync(default, default, default).ReturnsForAnyArgs(Task.FromResult(OpStatus.Ok));

        this.Contact = new ChannelContactSnapshot(this.An.ContactId, this.An.DisplayName, Phone);
        _ = this.Contacts.GetChannelContactAsync(default, default).ReturnsForAnyArgs(
            _ => Task.FromResult(new GetChannelContactOutcome(OpStatus.Ok, this.Contact)));
        this.ContactDeals = [this.An.Deal!];
        _ = this.Deals.GetContactDealsAsync(default, default).ReturnsForAnyArgs(
            _ => Task.FromResult(new ContactDealsOutcome(OpStatus.Ok, this.ContactDeals)));
        this.OpenTask = this.An.FollowUp;
        _ = this.FollowUps.GetFollowUpsAsync(default, default).ReturnsForAnyArgs(
            _ => Task.FromResult(new GetFollowUpsOutcome(OpStatus.Ok, this.OpenTask, this.FinishedTasks)));
        this.Tag = new TagSnapshot(Guid.CreateVersion7(), "Khách quen", 0xFF1E88E5, 0, false);
        _ = this.Tags.ListTagsAsync(default, default).ReturnsForAnyArgs(Task.FromResult(new ListTagsOutcome(OpStatus.Ok, [this.Tag])));
        _ = this.Conversations.GetConversationAsync(default, default).ReturnsForAnyArgs(
            call => Task.FromResult(new GetConversationOutcome(OpStatus.Ok, new ConversationSnapshot(
                call.ArgAt<Guid>(0), Guid.CreateVersion7(), ChannelKind.ZaloPersonal, this.An.ContactId, this.An.DisplayName, Guid.Empty,
                1, 1, 0, this.Now, "bí mật trong tin nhắn", [Colleague], [this.Tag.TagId]))));

        _ = this.Members.SearchOrganizationMembersAsync(default!, default, default!, default, default).ReturnsForAnyArgs(
            Task.FromResult(new MemberSearchSnapshot(
                OpStatus.Ok,
                [new OrganizationMemberSnapshot(Me, "Tôi Nguyễn", "me@example.com"), new OrganizationMemberSnapshot(Colleague, "Đồng Nghiệp", "b@example.com")],
                false,
                string.Empty,
                Guid.Empty)));
    }

    public long Now { get; }

    public ICustomerSocketClient Customers { get; }

    public IDealSocketClient Deals { get; }

    public IFollowUpSocketClient FollowUps { get; }

    public IChannelContactSocketClient Contacts { get; }

    public IConversationSocketClient Conversations { get; }

    public ITagSocketClient Tags { get; }

    public IMemberSocketClient Members { get; }

    public FakeDealStages Stages { get; }

    public CustomerSnapshot An { get; }

    public CustomerSnapshot Binh { get; }

    public CustomerSnapshot Chi { get; }

    public List<CustomerSnapshot> Rows { get; set; }

    /// <summary>Gets the rows of the two closing columns; the deal of a row is the closed one.</summary>
    public List<CustomerSnapshot> ClosedRows { get; } = [];

    public OpStatus ListStatus { get; set; } = OpStatus.Ok;

    public ChannelContactSnapshot Contact { get; set; }

    public IReadOnlyList<DealSnapshot> ContactDeals { get; set; }

    public FollowUpSnapshot? OpenTask { get; set; }

    public IReadOnlyList<FollowUpSnapshot> FinishedTasks { get; set; } = [];

    public TagSnapshot Tag { get; }

    public Action<string[]>? PushPermissions { get; private set; }

    public Action<DealSnapshot>? PushDeal { get; private set; }

    public Action<FollowUpChange>? PushTask { get; private set; }

    public Action<ChannelContactSnapshot>? PushContact { get; private set; }

    public IDisposable DealSubscription { get; } = Substitute.For<IDisposable>();

    public IDisposable TaskSubscription { get; } = Substitute.For<IDisposable>();

    public DealSnapshot DealOf(Guid contact, Guid stage, long version = 1, DealOutcome outcome = DealOutcome.Open, DealLostReason reason = default)
        => new(Guid.CreateVersion7(), contact, stage, "Cần khóa học", 2_000_000, outcome, reason, Me, Guid.CreateVersion7(),
            this.Now - 100_000, this.Now - 100_000, outcome == DealOutcome.Open ? 0 : this.Now - 1_000, Guid.Empty, version);

    public static FollowUpSnapshot FinishedTask(Guid contact, long done, string note)
        => new(Guid.CreateVersion7(), contact, Guid.CreateVersion7(), FollowUpKind.Call, note, done, Me, Me, done, 2, done, Me);

    private Func<Guid, Guid, FollowUpSnapshot> FollowUpOf(Guid member, long inMs, FollowUpKind kind, string note)
        => (contact, conversation) => new FollowUpSnapshot(
            Guid.CreateVersion7(), contact, conversation, kind, note, this.Now + inMs, member, member, this.Now - 200_000, 1, 0, Guid.Empty);

    private CustomerSnapshot Row(string name, DealStageSnapshot? stage, Func<Guid, Guid, FollowUpSnapshot> task)
    {
        Guid contact = Guid.CreateVersion7();
        Guid conversation = Guid.CreateVersion7();
        return new CustomerSnapshot(
            contact, name, conversation, ChannelKind.ZaloPersonal, [Colleague], this.Now,
            stage is null ? null : this.DealOf(contact, stage.StageId), task(contact, conversation));
    }

    // A test that sets another answer calls with default arguments while doing so, so neither helper may throw on them.
    private DealSnapshot? Moved(Guid dealId, Guid stageId)
        => this.Rows.Select(static r => r.Deal).FirstOrDefault(d => d?.DealId == dealId) is { } deal
            ? deal with { StageId = stageId, Version = 2 }
            : null;

    /// <summary>Makes a second shared pipeline, whose first two steps are named like those of the first.</summary>
    public DealPipelineSnapshot AddSupport(bool canUse = true)
    {
        Guid id = Guid.CreateVersion7();
        DealPipelineSnapshot support = new(
            id, "Chăm sóc lại", 1, false, Guid.Empty, true, [], false, canUse, true,
            [New with { StageId = Guid.CreateVersion7(), PipelineId = id }, Advise with { StageId = Guid.CreateVersion7(), PipelineId = id }]);
        this.Use(FakeDealStages.Sales([New, Advise, Quote, Old]), support);
        return support;
    }

    /// <summary>Lists these pipelines and lets the list of customers tell them apart.</summary>
    public void Use(params DealPipelineSnapshot[] pipelines)
    {
        this.Stages.ReturnsPipelines(OpStatus.Ok, pipelines);
        foreach (DealPipelineSnapshot pipeline in pipelines)
        {
            this.StepsOf[pipeline.PipelineId] = [.. pipeline.Stages.Select(static s => s.StageId)];
        }
    }

    public Dictionary<Guid, Guid[]> StepsOf { get; } = [];

    /// <summary>Adds a customer whose open deal stands on <paramref name="stage"/>.</summary>
    public CustomerSnapshot AddCustomer(string name, DealStageSnapshot? stage, long taskInMs = 60 * 60_000L)
    {
        CustomerSnapshot row = this.Row(name, stage, this.FollowUpOf(Me, taskInMs, FollowUpKind.Call, string.Empty));
        this.Rows = [.. this.Rows, row];
        return row;
    }

    private ClosedDealListOutcome ClosedPage(ClosedDealQuery? query)
        => new(OpStatus.Ok, [.. this.ClosedRows.Where(r => r.Deal?.Outcome == query?.Outcome)], null);

    private CustomerListOutcome Page(CustomerListQuery? query)
    {
        if (this.ListStatus != OpStatus.Ok || query is null)
        {
            return new CustomerListOutcome(this.ListStatus, [], null);
        }

        List<CustomerSnapshot> rows = [.. this.Rows
            .Where(r => query.StageId == Guid.Empty || r.Deal?.StageId == query.StageId)
            .Where(r => !this.StepsOf.TryGetValue(query.PipelineId, out Guid[]? steps) || (r.Deal is { } deal && steps.Contains(deal.StageId)))
            .Where(r => !query.Mine || r.FollowUp?.MemberId == Me)];
        return new CustomerListOutcome(OpStatus.Ok, rows, null);
    }
}
