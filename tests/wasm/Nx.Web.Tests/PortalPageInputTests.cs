// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;
using NSubstitute;
using Nx.Contracts.Chat.Administration;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.DataSubjects;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Sessions;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.Socket.Identity;
using Nx.Socket.Omnichannel;
using Nx.Socket.Storage;
using Nx.Web.Pages;
using Nx.Web.ViewModels.Configuration;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

/// <summary>
/// Drives the real data-request, routing and storage pages over a real <see cref="AdminSession"/>: what they show and
/// what they tell the update script about unsaved input. Without resources a text is its key.
/// </summary>
public sealed class PortalPageInputTests : IAsyncLifetime
{
    private static readonly Guid s_account = Guid.CreateVersion7();
    private static readonly Guid s_named = Guid.CreateVersion7();
    private static readonly Guid s_erased = Guid.CreateVersion7();
    private static readonly Guid s_failed = Guid.CreateVersion7();
    private static readonly Guid s_slow = Guid.CreateVersion7();

    private readonly ISocketSession _client = SessionFactoryFake.NewSession();
    private readonly RecordingJs _js = new();
    private readonly FakeTimeProvider _time = new();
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
    public async Task DataRequests_ListRefused_SaysWhatIsKnownOfEachSubject_AndAsksOncePerSignIn()
    {
        this.ServeRequests();
        AdminSession admin = await this.SignInAsync([AdminPermissions.ExportMember, AdminPermissions.MemberRead]).ConfigureAwait(true);
        using ServiceProvider provider = this.Services(admin);
        using PageRenderer renderer = new(provider);

        await renderer.RenderAsync<DataRequests>().ConfigureAwait(true);

        Assert.Equal(["An", "ErasedMemberName", "Dsr_Subject_NameUnavailable", string.Empty], await renderer.SubjectsAsync().ConfigureAwait(true));
        Assert.DoesNotContain(await renderer.ElementsAsync().ConfigureAwait(true), static e => e.Id == "gs-open");

        using PageRenderer again = new(provider);
        await again.RenderAsync<DataRequests>().ConfigureAwait(true);

        Assert.Equal(4, FakeDirectory.Lookups(this._client.Members));
    }

    [Fact]
    public async Task DataRequests_ReaderOfConversations_HasTheCustomerButton()
    {
        this.ServeRequests();
        AdminSession admin = await this.SignInAsync([AdminPermissions.ExportMember, AdminPermissions.ConversationRead]).ConfigureAwait(true);
        using ServiceProvider provider = this.Services(admin);
        using PageRenderer renderer = new(provider);

        await renderer.RenderAsync<DataRequests>().ConfigureAwait(true);

        _ = Assert.Single(await renderer.ElementsAsync().ConfigureAwait(true), static e => e.Id == "gs-open");
    }

    [Fact]
    public async Task Routing_ReportsUnsavedInput_UntilItIsSavedTakenBackOrLeft()
    {
        _ = this._client.Routing.GetRoutingSettingsAsync(s_account, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GetRoutingSettingsOutcome(OpStatus.Ok, new RoutingSettingsSnapshot
            {
                ChannelAccountId = s_account,
                Mode = RoutingMode.RoundRobin,
                Agents = [new RoutingAgentSnapshot(s_named, 2, 0)],
            })));
        _ = this._client.Routing.SetRoutingSettingsAsync(Arg.Any<RoutingSettingsSnapshot>(), Arg.Any<bool>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Ok));
        _ = this._client.Routing.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListAgentAvailabilityOutcome(OpStatus.Forbidden, [])));
        this.ServeMembers();
        AdminSession admin = await this.SignInAsync(["*"]).ConfigureAwait(true);
        using ServiceProvider provider = this.Services(admin);
        ParameterView parameters = ParameterView.FromDictionary(
            new Dictionary<string, object?> { [nameof(ChannelRouting.AccountIdText)] = s_account.ToString() });
        using (PageRenderer renderer = new(provider))
        {
            await renderer.RenderAsync<ChannelRouting>(parameters).ConfigureAwait(true);
            Assert.False(this._js.Busy("routing"));

            await renderer.RaiseAsync(static e => e.Id == "routing-mode-Manual", "onchange", new ChangeEventArgs { Value = true }).ConfigureAwait(true);
            Assert.True(this._js.Busy("routing"));
            await renderer.RaiseAsync(static e => e.Id == "routing-mode-RoundRobin", "onchange", new ChangeEventArgs { Value = true }).ConfigureAwait(true);
            Assert.False(this._js.Busy("routing"));

            await renderer.RaiseAsync(static e => e.Class == "agent-weight", "onchange", new ChangeEventArgs { Value = "5" }).ConfigureAwait(true);
            Assert.True(this._js.Busy("routing"));
            await renderer.RaiseAsync(static e => e.Id == "routing-form", "onsubmit", EventArgs.Empty).ConfigureAwait(true);
            Assert.False(this._js.Busy("routing"));

            await renderer.RaiseAsync(static e => e.Class == "agent-weight", "onchange", new ChangeEventArgs { Value = "7" }).ConfigureAwait(true);
            Assert.True(this._js.Busy("routing"));
        }

        Assert.False(this._js.Busy("routing"));
    }

    [Fact]
    public async Task Storage_ReportsAnUnsavedLimit_UntilItIsSavedTakenBackOrLeft()
    {
        _ = this._client.Storage.GetStorageUsageAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new StorageUsageSnapshot { Status = OpStatus.Ok, TotalBytes = 10 }));
        _ = this._client.Storage.SetStorageLimitAsync(Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        AdminSession admin = await this.SignInAsync(["*"]).ConfigureAwait(true);
        using ServiceProvider provider = this.Services(admin);
        using (PageRenderer renderer = new(provider))
        {
            await renderer.RenderAsync<Storage>().ConfigureAwait(true);
            Assert.False(this._js.Busy("storage"));

            Task Type(string text) => renderer.RaiseAsync(static e => e.Id == "storage-limit-input", "oninput", new ChangeEventArgs { Value = text });

            await Type("5").ConfigureAwait(true);
            Assert.True(this._js.Busy("storage"));
            await Type(string.Empty).ConfigureAwait(true);
            Assert.False(this._js.Busy("storage"));

            await Type("6").ConfigureAwait(true);
            await renderer.RaiseAsync(static e => e.Id == "storage-limit", "onsubmit", EventArgs.Empty).ConfigureAwait(true);
            Assert.False(this._js.Busy("storage"));

            await Type("7").ConfigureAwait(true);
            Assert.True(this._js.Busy("storage"));
        }

        Assert.False(this._js.Busy("storage"));
    }

    [Fact]
    public async Task Rooms_SearchesTheMembersOfTheOpenRoom_AndShowsThemAsTheyCome()
    {
        Guid room = Guid.CreateVersion7();
        AdministeredRoomSnapshot listed = new(room, RoomKind.PublicChannel, "Lop", 2, 0, [], 1, 1, false, false, false);
        static Task<AdministeredRoomMembersOutcome> Page(Guid room, params string[] names)
            => Task.FromResult(new AdministeredRoomMembersOutcome(
                OpStatus.Ok, [.. names.Select(static n => new RoomMemberSnapshot(Guid.CreateVersion7(), n, RoomMemberRole.Member, Guid.Empty))], false));
        _ = this._client.RoomAdministration
            .ListRoomsAsync(Arg.Any<string>(), Arg.Any<AdministeredRoomKindFilter>(), Arg.Any<AdministeredRoomFilter>(), Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new AdministeredRoomsOutcome(OpStatus.Ok, [listed], false)));
        _ = this._client.RoomAdministration
            .ListMembersAsync(room, string.Empty, Guid.Empty, default, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Page(room, "Zed", "An"));
        _ = this._client.RoomAdministration
            .ListMembersAsync(room, "zz", Guid.Empty, default, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Page(room));
        AdminSession admin = await this.SignInAsync(["*"]).ConfigureAwait(true);
        using ServiceProvider provider = this.Services(admin);
        using PageRenderer renderer = new(provider);
        await renderer.RenderAsync<Rooms>().ConfigureAwait(true);

        await renderer.RaiseAsync(static e => e.Class.Contains("act-open", StringComparison.Ordinal), "onclick", new MouseEventArgs()).ConfigureAwait(true);
        Assert.Equal(
            ["Zed", "An"],
            (await renderer.ElementsAsync().ConfigureAwait(true)).Where(static e => e.Class == "cell-name").Select(static e => e.Text.ToString().Trim()));

        Task typed = renderer.RaiseAsync(static e => e.Id == "room-members-query", "oninput", new ChangeEventArgs { Value = "zz" });
        // The handler ends only after the pause, which the page's clock has to pass.
        for (int i = 0; i < 3000 && !typed.IsCompleted; i++)
        {
            this._time.Advance(MemberSearch.Debounce);
            await Task.Delay(10).ConfigureAwait(true);
        }

        await typed.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        List<Element> shown = await renderer.ElementsAsync().ConfigureAwait(true);
        Assert.DoesNotContain(shown, static e => e.Class == "cell-name");
        Assert.Equal("zz", shown.Single(static e => e.Id == "room-members-query").Attributes["value"]);
        // Announced: the focus stays in the search box, so nothing else says that the list emptied.
        Element empty = Assert.Single(shown, static e => e.Class == "state state--empty" && e.Text.ToString().Contains("Rooms_NoMemberMatch", StringComparison.Ordinal));
        Assert.Equal("status", empty.Attributes.GetValueOrDefault("role") as string);
    }

    private void ServeRequests()
    {
        static DataSubjectRequestSnapshot About(Guid member)
            => new(Guid.CreateVersion7(), DataSubjectRequestKind.Export, DataSubjectRequestStatus.Completed, member, 1, 2, 0, 0, false);

        static Task<(OpStatus, MemberProfileSnapshot?)> Profile(Guid member, string name)
            => Task.FromResult<(OpStatus, MemberProfileSnapshot?)>((
                OpStatus.Ok,
                new MemberProfileSnapshot(member, name, string.Empty, string.Empty, string.Empty, MemberGender.Unspecified, 0, 0, 0, Guid.Empty, Guid.Empty)));

        IReadOnlyList<DataSubjectRequestSnapshot> items = [About(s_named), About(s_erased), About(s_failed), About(s_slow)];
        _ = this._client.Compliance.ListDataSubjectRequestsAsync(Arg.Any<int>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, items)));
        _ = this._client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Forbidden, (IReadOnlyList<AdminMemberSnapshot>)[])));
        _ = this._client.Members.GetMemberProfileAsync(s_named, Arg.Any<CancellationToken>()).Returns(Profile(s_named, "An"));
        _ = this._client.Members.GetMemberProfileAsync(s_erased, Arg.Any<CancellationToken>()).Returns(Profile(s_erased, string.Empty));
        _ = this._client.Members.GetMemberProfileAsync(s_failed, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, MemberProfileSnapshot?)>((OpStatus.Fault, null)));
        _ = this._client.Members.GetMemberProfileAsync(s_slow, Arg.Any<CancellationToken>())
            .Returns(new TaskCompletionSource<(OpStatus, MemberProfileSnapshot?)>().Task);
    }

    private void ServeMembers()
    {
        IReadOnlyList<AdminMemberSnapshot> members = [new(s_named, "An", "an@acme.test", MemberStatus.Active, false, [], 0, 1, 1)];
        _ = this._client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, members)));
    }

    private async Task<AdminSession> SignInAsync(string[] permissions)
    {
        _ = this._client.DeviceSessions.AuthenticateSessionAsync(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new SessionAuthOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "nxs_rotated", Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), "Owner", permissions)));
        SessionFactoryFake factory = new();
        factory.Enqueue(this._client);
        InMemoryVault vault = new() { Local = new VaultEntry("nxs_stored", "acme", Guid.CreateVersion7().ToString(), "Owner") };
        ServerOptions options = new() { WebSocketUrl = "wss://nx.example.com/ws/", PublicKeyHex = new string('a', 64), OrganizationSlug = "acme" };
        AdminSession admin = new(
            options, "admin.example.com", factory, vault, new RecordingLock(), new FakeTimeProvider(), InMemoryServerKeyStore.ConfiguredTrust(options));
        this._created.Add(admin);
        await admin.StartAsync().ConfigureAwait(true);
        return admin;
    }

    private ServiceProvider Services(AdminSession admin)
    {
        Assembly portal = typeof(DataRequests).Assembly;
        ServiceCollection services = new();
        _ = services.AddSingleton(new PageFolds());
        _ = services.AddLogging();
        _ = services.AddLocalization();
        _ = services.AddSingleton(admin);
        _ = services.AddSingleton<TimeProvider>(this._time);
        _ = services.AddSingleton<IJSRuntime>(this._js);
        _ = services.AddSingleton<NavigationManager>(new FixedNavigation());
        _ = services.AddSingleton(_ => new StaffReminderWatch(() => admin.StaffRecords, admin.Can, () => admin.IsOrganizationAdmin, new FakeTimeProvider()));
        _ = services.AddSingleton(_ => new ChannelAccountsScreen(() => admin.ChannelAccounts, admin.Can, new FakeTimeProvider()));
        // The page's browser services are internal to the portal; the container can still build them.
        _ = services.AddSingleton(portal.GetType("Nx.Web.Services.UpdateBridge", throwOnError: true)!);
        _ = services.AddSingleton(portal.GetType("Nx.Web.Services.ToastService", throwOnError: true)!);
        return services.BuildServiceProvider();
    }

    private sealed class FixedNavigation : NavigationManager
    {
        public FixedNavigation() => this.Initialize("https://admin.example.com/", "https://admin.example.com/");
    }

    private sealed class RecordingJs : IJSRuntime
    {
        private readonly Dictionary<string, bool> _busy = new(StringComparer.Ordinal);

        public bool Busy(string key) => this._busy[key];

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
        {
            if (identifier == "nxUpdate.setBusy")
            {
                this._busy[(string)args![0]!] = (bool)args[1]!;
            }

            return default;
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args)
            => this.InvokeAsync<TValue>(identifier, args);
    }

    private sealed class Element(string name)
    {
        public string Name { get; } = name;

        public Dictionary<string, object?> Attributes { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, ulong> Handlers { get; } = new(StringComparer.Ordinal);

        public StringBuilder Text { get; } = new();

        public string Id => this.Attributes.GetValueOrDefault("id") as string ?? string.Empty;

        public string Class => this.Attributes.GetValueOrDefault("class") as string ?? string.Empty;
    }

    /// <summary>A renderer that reads the elements a page shows now and raises their events.</summary>
    [SuppressMessage("Usage", "BL0006", Justification = "No public API raises a DOM event on a rendered element.")]
    private sealed class PageRenderer(IServiceProvider services) : Renderer(services, NullLoggerFactory.Instance)
    {
        private int _root;

        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

        public Task RenderAsync<TPage>(ParameterView? parameters = null)
            where TPage : IComponent
            => this.Dispatcher.InvokeAsync(() =>
            {
                this._root = this.AssignRootComponentId(this.InstantiateComponent(typeof(TPage)));
                return this.RenderRootComponentAsync(this._root, parameters ?? ParameterView.Empty);
            });

        public Task<List<Element>> ElementsAsync()
            => this.Dispatcher.InvokeAsync(() =>
            {
                List<Element> elements = [];
                this.Read(this._root, elements, []);
                return elements;
            });

        public async Task<string[]> SubjectsAsync()
            => [.. (await this.ElementsAsync().ConfigureAwait(true))
                .Where(static e => (e.Attributes.GetValueOrDefault("data-label") as string) == "Dsr_Col_Subject")
                .Select(static e => e.Text.ToString().Trim())];

        public async Task RaiseAsync(Func<Element, bool> match, string handler, EventArgs args)
        {
            Element element = (await this.ElementsAsync().ConfigureAwait(true)).Single(match);
            await this.Dispatcher.InvokeAsync(() => this.DispatchEventAsync(element.Handlers[handler], null, args)).ConfigureAwait(true);
        }

        protected override void HandleException(Exception exception) => ExceptionDispatchInfo.Capture(exception).Throw();

        protected override Task UpdateDisplayAsync(in RenderBatch renderBatch) => Task.CompletedTask;

        private void Read(int componentId, List<Element> elements, List<Element> open)
        {
            ArrayRange<RenderTreeFrame> frames = this.GetCurrentRenderTreeFrames(componentId);
            this.Read(frames.Array, 0, frames.Count, elements, open);
        }

        private void Read(RenderTreeFrame[] frames, int start, int end, List<Element> elements, List<Element> open)
        {
            for (int i = start; i < end; i++)
            {
                RenderTreeFrame frame = frames[i];
                if (frame.FrameType == RenderTreeFrameType.Element)
                {
                    Element element = new(frame.ElementName);
                    int after = i + frame.ElementSubtreeLength;
                    for (int j = i + 1; j < after && frames[j].FrameType == RenderTreeFrameType.Attribute; j++)
                    {
                        element.Attributes[frames[j].AttributeName] = frames[j].AttributeValue;
                        if (frames[j].AttributeEventHandlerId != 0)
                        {
                            element.Handlers[frames[j].AttributeName] = frames[j].AttributeEventHandlerId;
                        }
                    }

                    elements.Add(element);
                    open.Add(element);
                    this.Read(frames, i + 1, after, elements, open);
                    open.RemoveAt(open.Count - 1);
                    i = after - 1;
                }
                else if (frame.FrameType is RenderTreeFrameType.Text or RenderTreeFrameType.Markup)
                {
                    foreach (Element parent in open)
                    {
                        _ = parent.Text.Append(frame.TextContent);
                    }
                }
                else if (frame.FrameType == RenderTreeFrameType.Component)
                {
                    this.Read(frame.ComponentId, elements, open);
                    i += frame.ComponentSubtreeLength - 1;
                }
            }
        }
    }
}
