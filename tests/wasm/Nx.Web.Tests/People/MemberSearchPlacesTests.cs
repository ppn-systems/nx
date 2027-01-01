// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Compliance;
using Nx.Socket.Identity.Members;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Routing;
using Nx.Web.Tests.Omnichannel;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.AuditLog;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.People;

/// <summary>
/// The places of the portal that pick or list people, in an organization of 500: somebody past the 200th name is found,
/// and opening a place costs a fixed number of requests.
/// </summary>
public sealed class MemberSearchPlacesTests
{
    private const int Size = 500;

    // The 400th name in order.
    private static readonly Guid s_far = FakeMemberDirectory.Id(399);
    private static readonly Guid s_account = Guid.Parse("00000000-0000-0000-0000-00000000acc0");

    private static ISocketSession Client(int size = Size)
    {
        ISocketSession client = Substitute.For<ISocketSession>();
        FakeMemberDirectory.Serve(client.Members, FakeMemberDirectory.Numbered(size));
        _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Forbidden, (IReadOnlyList<AdminMemberSnapshot>)[])));
        _ = client.Roles.ListOrganizationRolesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, Array.Empty<OrganizationRoleDefinitionWire>())));
        _ = client.Compliance.ListAuditLogAsync(Arg.Any<AuditLogFilter>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, (IReadOnlyList<AuditEntrySnapshot>)[], false)));
        return client;
    }

    // Answers of the search are held until the test lets them go, in the order the test chooses.
    private static List<(string Query, TaskCompletionSource<MemberSearchSnapshot> Answer)> Held(IMemberSocketClient members, SemaphoreSlim sent)
    {
        List<(string, TaskCompletionSource<MemberSearchSnapshot>)> held = [];
        _ = members.SearchOrganizationMembersAsync(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                TaskCompletionSource<MemberSearchSnapshot> answer = new();
                held.Add((call.ArgAt<string>(0), answer));
                _ = sent.Release();
                return answer.Task;
            });
        return held;
    }

    private static MemberSearchSnapshot One(int number)
        => new(OpStatus.Ok, [FakeMemberDirectory.Numbered(Size)[number]], false, string.Empty, Guid.Empty);

    [Fact]
    public async Task Search_FindsSomebodyPastThe200th_AndReadsTheNextPageOnDemand()
    {
        ISocketSession client = Client();
        FakeTimeProvider time = new();
        using MemberSearch search = new(() => client.Members, time);

        await search.OpenAsync().ConfigureAwait(true);
        Assert.Equal(MemberSearch.PickerPageSize, search.Results.Count);
        Assert.True(search.HasMore);
        await search.LoadMoreAsync().ConfigureAwait(true);
        Assert.Equal(2 * MemberSearch.PickerPageSize, search.Results.Count);
        Assert.Equal(search.Results.Count, search.Results.Select(static m => m.MemberId).Distinct().Count());

        await FakeMemberDirectory.TypeAsync(search, "member 0399", time).ConfigureAwait(true);

        Assert.Equal(s_far, Assert.Single(search.Results).MemberId);
        Assert.False(search.HasMore);
    }

    [Fact]
    public async Task Search_SendsOnceAfterAPause_AndDropsTheAnswerToAnOlderText()
    {
        ISocketSession client = Client();
        using SemaphoreSlim sent = new(0);
        List<(string Query, TaskCompletionSource<MemberSearchSnapshot> Answer)> held = Held(client.Members, sent);
        FakeTimeProvider time = new();
        using MemberSearch search = new(() => client.Members, time);
        Task open = search.OpenAsync();

        search.SetQuery("a");
        search.SetQuery("ab");
        _ = Assert.Single(held);
        time.Advance(MemberSearch.Debounce);
        Task older = search.Settled;
        Assert.True(await sent.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true));
        Assert.True(await sent.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true));
        search.SetQuery("abc");
        time.Advance(MemberSearch.Debounce);
        Task newer = search.Settled;
        Assert.True(await sent.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true));
        Assert.Equal(["", "ab", "abc"], held.Select(static h => h.Query));

        held[2].Answer.SetResult(One(3));
        await newer.ConfigureAwait(true);
        held[1].Answer.SetResult(One(2));
        held[0].Answer.SetResult(One(1));
        await older.ConfigureAwait(true);
        await open.ConfigureAwait(true);

        Assert.Equal(FakeMemberDirectory.Id(3), Assert.Single(search.Results).MemberId);
    }

    [Fact]
    public async Task Search_FailureIsNotNobody_AndRetryAsksForTheSamePage()
    {
        ISocketSession client = Client();
        using MemberSearch search = new(() => client.Members, new FakeTimeProvider());
        await search.OpenAsync().ConfigureAwait(true);
        FakeMemberDirectory.Serve(client.Members, FakeMemberDirectory.Numbered(Size), OpStatus.Unavailable);

        await search.LoadMoreAsync().ConfigureAwait(true);

        Assert.Equal(ScreenErrors.ForStatus(OpStatus.Unavailable), search.ErrorKey);
        Assert.False(search.HasNoMatches);
        Assert.Equal(MemberSearch.PickerPageSize, search.Results.Count);

        FakeMemberDirectory.Serve(client.Members, FakeMemberDirectory.Numbered(Size));
        await search.RetryAsync().ConfigureAwait(true);

        Assert.Null(search.ErrorKey);
        Assert.Equal(2 * MemberSearch.PickerPageSize, search.Results.Count);
    }

    [Fact]
    public async Task MembersTable_WithoutAdminRights_SearchesTheServer_KeepsTheTextOverAReconnect()
    {
        ISocketSession first = Client();
        ISocketSession current = first;
        using MemberSearchOwner owner = new(new MembersScreen(
            () => current.Members, () => current.Roles, () => current.Compliance, static node => node != AdminPermissions.MemberUpdate && node != AdminPermissions.MemberDisable, time: new FakeTimeProvider()));
        MembersScreen screen = owner.Screen;

        await screen.LoadAsync().ConfigureAwait(true);

        Assert.False(screen.IsAdminList);
        Assert.Equal(MemberSearchSnapshot.MaxPageSize, screen.Visible.Count);
        Assert.True(screen.Search.HasMore);
        Assert.Equal(1, FakeMemberDirectory.Searches(first.Members));
        Assert.Equal(0, FakeMemberDirectory.Lookups(first.Members));
        await screen.Search.LoadMoreAsync().ConfigureAwait(true);
        Assert.Equal(2 * MemberSearchSnapshot.MaxPageSize, screen.Visible.Count);

        screen.Query = "member 0399";
        current = Client();
        await screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal("member 0399", screen.Query);
        Assert.Equal(s_far, Assert.Single(screen.Visible).MemberId);
    }

    [Fact]
    public async Task MembersTable_WithoutTheDirectoryRight_ShowsTheRefusalAndNoRows()
    {
        ISocketSession client = Client();
        FakeMemberDirectory.Serve(client.Members, FakeMemberDirectory.Numbered(Size), OpStatus.Forbidden);
        using MemberSearchOwner owner = new(new MembersScreen(
            () => client.Members, () => client.Roles, () => client.Compliance, static _ => false));

        await owner.Screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(ScreenErrors.ForStatus(OpStatus.Forbidden), owner.Screen.ListErrorKey);
        Assert.Empty(owner.Screen.Visible);
        _ = await client.Members.DidNotReceive().ListMembersForAdminAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MemberPage_WithoutAdminRights_FindsSomebodyPastThePage_WithOneLookup()
    {
        ISocketSession client = Client();
        using MemberSearchOwner owner = new(new MembersScreen(
            () => client.Members, () => client.Roles, () => client.Compliance, static node => node == AdminPermissions.MemberRead));
        MemberPageScreen page = new(owner.Screen, () => client.DeviceSessions, () => client.Compliance, static node => node == AdminPermissions.MemberRead, s_far, static () => Task.CompletedTask, static () => Task.FromResult(OpStatus.Ok));

        await page.LoadAsync().ConfigureAwait(true);

        Assert.Equal(MemberPageState.Ready, page.State);
        Assert.Equal("Member 0399", page.Member!.DisplayName);
        // The list's page, one lookup, and one search that says the account is not locked.
        Assert.Equal(2, FakeMemberDirectory.Searches(client.Members));
        Assert.Equal(1, FakeMemberDirectory.Lookups(client.Members));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Audit_Opening_AsksNothingOfTheSearch_AndNamesAFilteredPersonAlone(bool admin)
    {
        ISocketSession client = Client();
        if (admin)
        {
            _ = client.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((
                OpStatus.Ok,
                (IReadOnlyList<AdminMemberSnapshot>)[.. FakeMemberDirectory.Numbered(Size).Select(static m => new AdminMemberSnapshot(m.MemberId, m.DisplayName, m.Email, MemberStatus.Active, false, [], 0, 0, 0))])));
        }

        FakeTimeProvider time = new();
        AuditLogScreen screen = new(() => client.Compliance, () => client.Members, static _ => true, time, TimeZoneInfo.Utc);

        await screen.ShowAsync("audit?actor=" + s_far.ToString("D")).ConfigureAwait(true);

        Assert.Equal(!admin, screen.SearchesServer);
        Assert.Equal("Member 0399", screen.NameOf(s_far));
        Assert.Equal(0, FakeMemberDirectory.Searches(client.Members));
        Assert.Equal(admin ? 0 : 1, FakeMemberDirectory.Lookups(client.Members));
        if (admin)
        {
            screen.ActorPicker.Search("member 0399");
            Assert.Equal(s_far, Assert.Single(screen.ActorPicker.Matches).MemberId);
            return;
        }

        // The box opens with its first page; a filter change keeps the name of who was picked.
        await screen.TargetSearch.OpenAsync().ConfigureAwait(true);
        await FakeMemberDirectory.TypeAsync(screen.TargetSearch, "member 0450", time).ConfigureAwait(true);
        Guid picked = Assert.Single(screen.TargetSearch.Results).MemberId;
        await screen.ShowAsync("audit?target=" + picked.ToString("D")).ConfigureAwait(true);

        Assert.Equal("Member 0450", screen.NameOf(picked));
        Assert.Equal(picked, screen.Query.TargetMemberId);
        Assert.False(screen.TargetSearch.IsOpen);
        Assert.Equal(1, FakeMemberDirectory.Lookups(client.Members));
    }

    [Fact]
    public async Task ChannelManager_PastThe200th_IsNamed_PickedAndKeptWhileThePagesDoNotListThem()
    {
        ISocketSession client = Client();
        IChannelAccountSocketClient omni = Substitute.For<IChannelAccountSocketClient>();
        _ = omni.SetChannelAccountManagerAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        FakeTimeProvider time = new();
        using ChannelManagerPicker picker = new(() => omni, () => client.Members, static () => Task.CompletedTask, time);

        // Opening the channels page: one page of names, and one lookup for the manager it does not reach.
        await picker.NameManagersAsync([s_far, s_far, Guid.Empty]).ConfigureAwait(true);

        Assert.Equal("Member 0399", picker.NameOf(s_far));
        Assert.Equal(1, FakeMemberDirectory.Searches(client.Members));
        Assert.Equal(1, FakeMemberDirectory.Lookups(client.Members));

        await picker.OpenAsync(ChannelTestSupport.Account("Zalo Sales", ChannelAccountState.Active, manager: s_far)).ConfigureAwait(true);
        Assert.Equal(2, FakeMemberDirectory.Searches(client.Members));
        Assert.Equal(1, FakeMemberDirectory.Lookups(client.Members));
        Assert.Equal(s_far, picker.Chosen!.MemberId);

        await FakeMemberDirectory.TypeAsync(picker.Search, "member 0450", time).ConfigureAwait(true);
        Guid next = Assert.Single(picker.Search.Results).MemberId;
        picker.Select(next);
        await FakeMemberDirectory.TypeAsync(picker.Search, "member 0001", time).ConfigureAwait(true);

        Assert.Equal(next, picker.Chosen!.MemberId);
        Assert.True(picker.CanSave);
        Assert.True(await picker.SaveAsync());
        _ = await omni.Received(1).SetChannelAccountManagerAsync(Arg.Any<Guid>(), next, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChannelManagers_ManyUnknown_AreAskedWithinTheBudget_AndOnlyOnce()
    {
        ISocketSession client = Client();
        using ChannelManagerPicker picker = new(() => null, () => client.Members, static () => Task.CompletedTask);
        Guid[] managers = [.. Enumerable.Range(300, 40).Select(FakeMemberDirectory.Id)];

        await picker.NameManagersAsync(managers).ConfigureAwait(true);
        await picker.NameManagersAsync(managers).ConfigureAwait(true);

        Assert.Equal(MemberReading.LookupBudget, FakeMemberDirectory.Lookups(client.Members));
        Assert.Equal(1, FakeMemberDirectory.Searches(client.Members));
    }

    [Fact]
    public async Task Routing_Opening_NamesThePoolAndAddsSomebodyPastThe200th()
    {
        ISocketSession client = Client();
        IRoutingSocketClient omni = Substitute.For<IRoutingSocketClient>();
        _ = omni.GetRoutingSettingsAsync(s_account, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new GetRoutingSettingsOutcome(
            OpStatus.Ok,
            Settings([new RoutingAgentSnapshot(s_far, 1, 0)]))));
        _ = omni.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ListAgentAvailabilityOutcome(OpStatus.Ok, [])));
        FakeTimeProvider time = new();
        using RoutingScreen screen = new(() => omni, () => client.Members, s_account, time);

        await screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal("Member 0399", screen.DisplayNameOf(s_far));
        Assert.Equal(1, FakeMemberDirectory.Searches(client.Members));
        Assert.Equal(1, FakeMemberDirectory.Lookups(client.Members));

        await screen.Search.OpenAsync().ConfigureAwait(true);
        await FakeMemberDirectory.TypeAsync(screen.Search, "member 0450", time).ConfigureAwait(true);
        Guid picked = Assert.Single(screen.Search.Results).MemberId;
        Assert.True(screen.AddAgent(picked));
        screen.Search.Close();

        Assert.Equal("Member 0450", screen.DisplayNameOf(picked));
        Assert.Equal([s_far, picked], screen.Agents.Select(static a => a.MemberId));
    }

    [Fact]
    public async Task Availability_Opening_NamesAgentsPastThe200th_WithinTheBudget()
    {
        ISocketSession client = Client();
        IRoutingSocketClient omni = Substitute.For<IRoutingSocketClient>();
        _ = omni.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ListAgentAvailabilityOutcome(
            OpStatus.Ok,
            [.. Enumerable.Range(300, 15).Select(static i => new AgentAvailabilitySnapshot(FakeMemberDirectory.Id(i), AgentAvailability.Available, true, 0))])));
        PermissionSet rights = new([AdminPermissions.MemberRead, AdminPermissions.ConversationRead]);
        using AvailabilityScreen screen = new(() => omni, () => client.Members, () => null, rights.Has, static () => Guid.Empty, new FakeTimeProvider());

        await screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(MemberReading.LookupBudget, screen.Rows.Count(static r => r.Name is not null));
        Assert.True(screen.SomeNamesMissing);
        Assert.Equal(1, FakeMemberDirectory.Searches(client.Members));
        Assert.Equal(MemberReading.LookupBudget, FakeMemberDirectory.Lookups(client.Members));

        // The next reading asks only for those still unnamed.
        await screen.RefreshAsync().ConfigureAwait(true);

        Assert.All(screen.Rows, static r => Assert.NotNull(r.Name));
        Assert.Equal(15, FakeMemberDirectory.Lookups(client.Members));
    }

    [Fact]
    public async Task Pickers_WithoutTheDirectoryRight_SayItIsRefused_AndAskForNobodyByName()
    {
        ISocketSession client = Client();
        FakeMemberDirectory.Serve(client.Members, FakeMemberDirectory.Numbered(Size), OpStatus.Forbidden);
        using ChannelManagerPicker picker = new(() => null, () => client.Members, static () => Task.CompletedTask);
        using RoutingScreen routing = new(() => null, () => client.Members, s_account);
        AuditLogScreen audit = new(() => client.Compliance, () => client.Members, static _ => true, new FakeTimeProvider(), TimeZoneInfo.Utc);

        await picker.OpenAsync(ChannelTestSupport.Account("Zalo Sales", ChannelAccountState.Active, manager: s_far)).ConfigureAwait(true);
        await routing.Search.OpenAsync().ConfigureAwait(true);
        await audit.ShowAsync("audit").ConfigureAwait(true);
        await audit.ActorSearch.OpenAsync().ConfigureAwait(true);

        foreach (MemberSearch search in new[] { picker.Search, routing.Search, audit.ActorSearch })
        {
            Assert.True(search.IsForbidden);
            Assert.False(search.HasNoMatches);
            Assert.Empty(search.Results);
        }

        Assert.Null(picker.Chosen);
        Assert.Empty(routing.Search.Results);
        Assert.Equal(0, FakeMemberDirectory.Lookups(client.Members));
    }

    [Fact]
    public async Task ChannelManager_AfterAReconnect_KeepsTheChoice_AndSearchesTheNewConnection()
    {
        ISocketSession first = Client();
        ISocketSession current = first;
        FakeTimeProvider time = new();
        using ChannelManagerPicker picker = new(() => null, () => current.Members, static () => Task.CompletedTask, time);
        await picker.OpenAsync(ChannelTestSupport.Account("Zalo Sales", ChannelAccountState.Active, manager: s_far)).ConfigureAwait(true);
        await FakeMemberDirectory.TypeAsync(picker.Search, "member 0450", time).ConfigureAwait(true);
        Guid picked = Assert.Single(picker.Search.Results).MemberId;
        picker.Select(picked);

        current = Client();
        await FakeMemberDirectory.TypeAsync(picker.Search, "member 0001", time).ConfigureAwait(true);

        Assert.Equal(1, FakeMemberDirectory.Searches(current.Members));
        Assert.Equal(picked, picker.SelectedMemberId);
        Assert.Equal("Member 0450", picker.Chosen!.DisplayName);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(Size)]
    public async Task ChannelWithoutAManager_IsNeverCalledNoLongerActive(int size)
    {
        ISocketSession client = Client(size);
        using ChannelManagerPicker picker = new(() => null, () => client.Members, static () => Task.CompletedTask);

        await picker.NameManagersAsync([Guid.Empty]).ConfigureAwait(true);

        Assert.False(picker.IsGone(Guid.Empty));
        Assert.Equal(0, FakeMemberDirectory.Lookups(client.Members));
    }

    [Fact]
    public async Task MemberPage_WithoutAdminRights_ReadsThePersonAgain_AndALockedAccountIsNotFound()
    {
        ISocketSession client = Client();
        using MemberSearchOwner owner = new(new MembersScreen(
            () => client.Members, () => client.Roles, () => client.Compliance, static node => node == AdminPermissions.MemberRead));
        MemberPageScreen page = new(owner.Screen, () => client.DeviceSessions, () => client.Compliance, static node => node == AdminPermissions.MemberRead, s_far, static () => Task.CompletedTask, static () => Task.FromResult(OpStatus.Ok));
        await page.LoadAsync().ConfigureAwait(true);
        Assert.Equal(MemberPageState.Ready, page.State);

        // Locked meanwhile: the search no longer lists them, the profile still answers.
        FakeMemberDirectory.Serve(client.Members, [.. FakeMemberDirectory.Numbered(Size).Where(static m => m.MemberId != s_far)]);
        _ = client.Members.GetMemberProfileAsync(s_far, Arg.Any<CancellationToken>()).Returns(Task.FromResult<(OpStatus, MemberProfileSnapshot?)>((
            OpStatus.Ok,
            new MemberProfileSnapshot(s_far, "Member 0399", "m0399@example.test", string.Empty, string.Empty, MemberGender.Unspecified, 0, 0, 0, Guid.Empty, Guid.Empty))));
        await page.LoadAsync().ConfigureAwait(true);

        Assert.Equal(MemberPageState.NotFound, page.State);
        Assert.Null(page.Member);
    }

    [Fact]
    public async Task ChannelManager_DialogShowsItsManager_AfterTheListSpentItsBudget_AndAFailureSpendsNothing()
    {
        ISocketSession client = Client();
        using ChannelManagerPicker picker = new(() => null, () => client.Members, static () => Task.CompletedTask);
        _ = client.Members.GetMemberProfileAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, MemberProfileSnapshot?)>((OpStatus.RateLimited, null)));
        await picker.NameManagersAsync([FakeMemberDirectory.Id(300)]).ConfigureAwait(true);
        FakeMemberDirectory.Serve(client.Members, FakeMemberDirectory.Numbered(Size));
        client.Members.ClearReceivedCalls();

        await picker.NameManagersAsync([.. Enumerable.Range(300, 40).Select(FakeMemberDirectory.Id)]).ConfigureAwait(true);
        Assert.Equal(MemberReading.LookupBudget, FakeMemberDirectory.Lookups(client.Members));

        await picker.OpenAsync(ChannelTestSupport.Account("Zalo Sales", ChannelAccountState.Active, manager: s_far)).ConfigureAwait(true);

        Assert.Equal("Member 0399", picker.Chosen!.DisplayName);
        Assert.Equal(MemberReading.LookupBudget + 1, FakeMemberDirectory.Lookups(client.Members));
    }

    [Fact]
    public async Task Routing_AfterAReconnect_KeepsThePersonAdded_AndTheirName()
    {
        ISocketSession client = Client();
        IRoutingSocketClient first = Routing([]);
        IRoutingSocketClient current = first;
        FakeTimeProvider time = new();
        using RoutingScreen screen = new(() => current, () => client.Members, s_account, time);
        await screen.LoadAsync().ConfigureAwait(true);
        await screen.Search.OpenAsync().ConfigureAwait(true);
        await FakeMemberDirectory.TypeAsync(screen.Search, "member 0450", time).ConfigureAwait(true);
        Guid picked = Assert.Single(screen.Search.Results).MemberId;
        _ = screen.AddAgent(picked);
        screen.Search.Close();

        current = Routing([]);
        screen.Sync();

        Assert.Equal(picked, Assert.Single(screen.Agents).MemberId);
        Assert.Equal("Member 0450", screen.DisplayNameOf(picked));
    }

    [Fact]
    public async Task Availability_AfterAReconnect_NamesTheSameAgents()
    {
        ISocketSession client = Client();
        IRoutingSocketClient current = Availability(8);
        PermissionSet rights = new([AdminPermissions.MemberRead, AdminPermissions.ConversationRead]);
        using AvailabilityScreen screen = new(() => current, () => client.Members, () => null, rights.Has, static () => Guid.Empty, new FakeTimeProvider());
        await screen.LoadAsync().ConfigureAwait(true);
        string?[] names = [.. screen.Rows.Select(static r => r.Name)];

        screen.SetOffline(true);
        current = Availability(8);
        screen.SetOffline(false);
        await screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(names, screen.Rows.Select(static r => r.Name));
        Assert.All(names, static n => Assert.NotNull(n));
    }

    [Theory]
    [InlineData("actor")]
    [InlineData("target")]
    public async Task Audit_AfterAReconnect_KeepsTheFilteredPersonAndTheirName(string filter)
    {
        ISocketSession first = Client();
        ISocketSession current = first;
        AuditLogScreen screen = new(() => current.Compliance, () => current.Members, static _ => true, new FakeTimeProvider(), TimeZoneInfo.Utc);
        await screen.ShowAsync("audit?" + filter + "=" + s_far.ToString("D")).ConfigureAwait(true);

        current = Client();
        await screen.ReloadAsync().ConfigureAwait(true);

        Assert.Equal(s_far, filter == "actor" ? screen.Query.ActorMemberId : screen.Query.TargetMemberId);
        Assert.Equal("Member 0399", screen.NameOf(s_far));
        _ = await current.Compliance.Received(1).ListAuditLogAsync(
            Arg.Is<AuditLogFilter>(f => (filter == "actor" ? f.ActorMemberId : f.TargetMemberId) == s_far), Arg.Any<CancellationToken>());
    }

    private static IRoutingSocketClient Routing(RoutingAgentSnapshot[] agents)
    {
        IRoutingSocketClient omni = Substitute.For<IRoutingSocketClient>();
        _ = omni.GetRoutingSettingsAsync(s_account, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new GetRoutingSettingsOutcome(OpStatus.Ok, Settings(agents))));
        _ = omni.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ListAgentAvailabilityOutcome(OpStatus.Ok, [])));
        return omni;
    }

    private static IRoutingSocketClient Availability(int agents)
    {
        IRoutingSocketClient omni = Substitute.For<IRoutingSocketClient>();
        _ = omni.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ListAgentAvailabilityOutcome(
            OpStatus.Ok,
            [.. Enumerable.Range(300, agents).Select(static i => new AgentAvailabilitySnapshot(FakeMemberDirectory.Id(i), AgentAvailability.Available, true, 0))])));
        return omni;
    }

    private static RoutingSettingsSnapshot Settings(RoutingAgentSnapshot[] agents) => new()
    {
        ChannelAccountId = s_account,
        Mode = RoutingMode.RoundRobin,
        OnlinePolicy = OnlinePolicy.IgnoreOnline,
        Visibility = VisibilityMode.AssignedOnly,
        Agents = agents,
    };

    private sealed class MemberSearchOwner(MembersScreen screen) : IDisposable
    {
        public MembersScreen Screen { get; } = screen;

        public void Dispose() => this.Screen.Search.Dispose();
    }
}
