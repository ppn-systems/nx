// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Members;
using Nx.Socket.Omnichannel.Abstractions;
using Nx.Socket.Omnichannel.Accounts;
using Nx.Socket.Omnichannel.Routing;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Screens.Omnichannel;
using Nx.Web.ViewModels.Screens.People;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests.Omnichannel;

public sealed class AvailabilityScreenTests
{
    private static readonly Guid s_self = Guid.CreateVersion7();
    private static readonly Guid s_an = Guid.CreateVersion7();
    private static readonly Guid s_binh = Guid.CreateVersion7();
    private static readonly Guid s_list = Guid.CreateVersion7();
    private static readonly Guid s_second = Guid.CreateVersion7();

    private sealed class Fixture
    {
        public IRoutingSocketClient Routing { get; } = Substitute.For<IRoutingSocketClient>();

        public IMemberSocketClient Members { get; } = Substitute.For<IMemberSocketClient>();

        public IChannelAccountSocketClient Accounts { get; } = Substitute.For<IChannelAccountSocketClient>();

        public FakeTimeProvider Time { get; } = new();

        public Action<AgentAvailabilitySnapshot>? Pushed { get; private set; }

        public Action<Guid>? ListPushed { get; private set; }

        public List<AgentAvailabilitySnapshot> Agents { get; } =
        [
            new(s_self, AgentAvailability.Away, true, 0),
            new(s_an, AgentAvailability.Available, true, 2),
            new(s_binh, AgentAvailability.Locked, false, 4),
        ];

        public AvailabilityScreen Screen { get; }

        public Fixture(params string[] permissions)
        {
            PermissionSet set = new(permissions.Length == 0 ? ["*"] : permissions);
            _ = this.Routing.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult(new ListAgentAvailabilityOutcome(OpStatus.Ok, [.. this.Agents])));
            _ = this.Routing.SubscribeAgentAvailabilityChanged(Arg.Do<Action<AgentAvailabilitySnapshot>>(c => this.Pushed = c)).Returns(Substitute.For<IDisposable>());
            _ = this.Routing.SubscribeRoutingSettingsChanged(Arg.Do<Action<Guid>>(c => this.ListPushed = c)).Returns(Substitute.For<IDisposable>());
            _ = this.Routing.SetAgentAvailabilityAsync(Arg.Any<Guid>(), Arg.Any<AgentAvailability>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(OpStatus.Ok));
            this.PoolIs(s_list, OnlinePolicy.IgnoreOnline, 0, s_an, s_binh);
            this.AccountsAre(s_list);
            IReadOnlyList<OrganizationMemberSnapshot> members =
            [
                new(s_self, "Quản Lý", "q@example.test"),
                new(s_an, "Đặng An", "a@example.test"),
                new(s_binh, "Bình", "b@example.test"),
            ];
            FakeMemberDirectory.Serve(this.Members, members);
            IReadOnlyList<AdminMemberSnapshot> all = [.. members.Select(static m => Admin(m.MemberId, m.DisplayName, MemberStatus.Active))];
            _ = this.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, all)));
            this.Screen = new AvailabilityScreen(() => this.Routing, () => this.Members, () => this.Accounts, set.Has, () => s_self, this.Time);
        }

        public void PoolIs(Guid account, OnlinePolicy policy, int cap, params Guid[] members)
            => this.Routing.GetRoutingSettingsAsync(account, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new GetRoutingSettingsOutcome(
                OpStatus.Ok,
                new RoutingSettingsSnapshot
                {
                    ChannelAccountId = account,
                    Mode = RoutingMode.RoundRobin,
                    OnlinePolicy = policy,
                    MaxUnrepliedPerAgent = cap,
                    Agents = [.. members.Select(static (m, i) => new RoutingAgentSnapshot(m, 1, i))],
                })));

        public void ListIs(Guid account, RoutingMode mode, params Guid[] members)
            => this.Routing.GetRoutingSettingsAsync(account, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new GetRoutingSettingsOutcome(
                OpStatus.Ok,
                new RoutingSettingsSnapshot
                {
                    ChannelAccountId = account,
                    Mode = mode,
                    Agents = [.. members.Select(static (m, i) => new RoutingAgentSnapshot(m, 1, i))],
                })));

        public void AccountsAre(params Guid[] ids)
            => this.Accounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ListChannelAccountsOutcome(
                OpStatus.Ok,
                [.. ids.Select(static id => new ChannelAccountSnapshot(id, ChannelKind.ZaloPersonal, "Kênh", ChannelAccountState.Active, string.Empty, 0))],
                true)));
    }

    private static AdminMemberSnapshot Admin(Guid id, string name, MemberStatus status)
        => new(id, name, "x@example.test", status, false, [], 0, 0, 0);

    private static async Task<Fixture> LoadedAsync(params string[] permissions)
    {
        Fixture f = new(permissions);
        await f.Screen.LoadAsync().ConfigureAwait(false);
        return f;
    }

    // From a pool thread, so that what waits for the answer has run when this returns.
    private static Task AnswerAsync(Action answer) => Task.Run(answer);

    private static AvailabilityRow Row(Fixture f, Guid id) => f.Screen.Rows.Single(r => r.MemberId == id);

    [Fact]
    public async Task Load_CountsOnlyAgentsOnAList_AndPutsThoseWhoNeedAttentionFirst()
    {
        Fixture f = await LoadedAsync();

        Assert.Equal(1, f.Screen.ReadyCount);
        Assert.Equal(1, f.Screen.ReadyOnlineCount);
        Assert.False(f.Screen.NobodyReady);
        Assert.Equal([s_binh, s_self, s_an], f.Screen.Rows.Select(static r => r.MemberId));
        Assert.True(Row(f, s_self).OnNoList);
        Assert.Equal("Bình", Row(f, s_binh).Name);
        Assert.False(f.Screen.ListsIncomplete);
    }

    [Fact]
    public async Task Load_AvailableAgentOnNoList_IsNotCountedForAManagerButIsWithoutLists()
    {
        Fixture manager = new();
        manager.Agents[0] = new(s_self, AgentAvailability.Available, true, 0);
        manager.Agents[1] = new(s_an, AgentAvailability.Away, true, 0);
        await manager.Screen.LoadAsync();

        Assert.Equal(0, manager.Screen.ReadyCount);
        Assert.True(manager.Screen.NobodyReady);

        Fixture agent = new(AdminPermissions.ConversationRead, AdminPermissions.MemberRead);
        agent.Agents[0] = new(s_self, AgentAvailability.Available, true, 0);
        await agent.Screen.LoadAsync();

        Assert.Equal(2, agent.Screen.ReadyCount);
        _ = await agent.Accounts.DidNotReceive().ListChannelAccountsAsync(Arg.Any<CancellationToken>());
        _ = await agent.Routing.DidNotReceive().GetRoutingSettingsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(OnlinePolicy.OnlineOnly, 0, false, 0, AgentBlocker.Offline)]
    [InlineData(OnlinePolicy.IgnoreOnline, 0, false, 9, AgentBlocker.None)]
    [InlineData(OnlinePolicy.IgnoreOnline, 3, true, 3, AgentBlocker.Full)]
    [InlineData(OnlinePolicy.IgnoreOnline, 3, true, 2, AgentBlocker.None)]
    public async Task Load_AppliesTheListRules(OnlinePolicy policy, int cap, bool online, int unreplied, AgentBlocker expected)
    {
        Fixture f = new();
        f.Agents[1] = new(s_an, AgentAvailability.Available, online, unreplied);
        f.PoolIs(s_list, policy, cap, s_an);

        await f.Screen.LoadAsync();

        Assert.Equal(expected, Row(f, s_an).Blocker);
    }

    [Fact]
    public async Task Load_OneOfTwoListsLetsTheAgentReceive_CountsThem()
    {
        Fixture f = new();
        f.Agents[1] = new(s_an, AgentAvailability.Available, false, 0);
        f.PoolIs(s_list, OnlinePolicy.OnlineOnly, 0, s_an);
        f.PoolIs(s_second, OnlinePolicy.IgnoreOnline, 0, s_an);
        f.AccountsAre(s_list, s_second);

        await f.Screen.LoadAsync();

        Assert.Equal(1, f.Screen.ReadyCount);
        Assert.Equal(0, f.Screen.ReadyOnlineCount);
    }

    // Each pair of reasons a person can have at once. Away and locked cannot both be set, and nobody on no list can be full.
    [Theory]
    [InlineData(AgentAvailability.Locked, false, true, false, true, DutyState.Inactive)]
    [InlineData(AgentAvailability.Away, false, true, false, true, DutyState.Inactive)]
    [InlineData(AgentAvailability.Available, false, false, false, true, DutyState.Inactive)]
    [InlineData(AgentAvailability.Available, false, true, true, true, DutyState.Inactive)]
    [InlineData(AgentAvailability.Available, false, true, false, false, DutyState.Inactive)]
    [InlineData(AgentAvailability.Locked, true, false, false, true, DutyState.Locked)]
    [InlineData(AgentAvailability.Locked, true, true, true, true, DutyState.Locked)]
    [InlineData(AgentAvailability.Locked, true, true, false, false, DutyState.Locked)]
    [InlineData(AgentAvailability.Away, true, false, false, true, DutyState.Away)]
    [InlineData(AgentAvailability.Away, true, true, true, true, DutyState.Away)]
    [InlineData(AgentAvailability.Away, true, true, false, false, DutyState.Away)]
    [InlineData(AgentAvailability.Available, true, false, false, false, DutyState.OnNoList)]
    [InlineData(AgentAvailability.Available, true, false, true, true, DutyState.Full)]
    public async Task OfTwoReasons_TheRowShowsTheOneThatDecides(
        AgentAvailability set, bool active, bool online, bool full, bool onList, DutyState expected)
    {
        Fixture f = new();
        f.Agents.Clear();
        f.Agents.Add(new(s_an, set, online, full ? 5 : 0));
        f.PoolIs(s_list, OnlinePolicy.IgnoreOnline, 5, onList ? s_an : s_binh);
        IReadOnlyList<AdminMemberSnapshot> all = [Admin(s_an, "Đặng An", active ? MemberStatus.Active : MemberStatus.Disabled)];
        _ = f.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, all)));

        await f.Screen.LoadAsync();

        Assert.Equal(expected, AvailabilityScreen.StateOf(Row(f, s_an)));
    }

    [Fact]
    public async Task Load_MemberNoLongerActive_DoesNotCountAndCannotBeChanged()
    {
        Fixture f = new("omnichannel.*", AdminPermissions.MemberRead);
        Guid gone = Guid.CreateVersion7();
        f.Agents.Add(new(gone, AgentAvailability.Available, false, 0));
        f.PoolIs(s_list, OnlinePolicy.IgnoreOnline, 0, gone);

        await f.Screen.LoadAsync();

        Assert.Equal(AgentBlocker.Inactive, Row(f, gone).Blocker);
        Assert.Equal(0, f.Screen.ReadyCount);
        Assert.Empty(f.Screen.ChoicesFor(Row(f, gone)));
    }

    [Fact]
    public async Task Filters_ByStateListAndNameWithoutAccents()
    {
        Fixture f = await LoadedAsync();

        f.Screen.Query = "dang";
        Assert.Equal([s_an], f.Screen.VisibleRows.Select(static r => r.MemberId));
        f.Screen.Query = string.Empty;
        f.Screen.StateFilter = DutyState.Locked;
        Assert.Equal([s_binh], f.Screen.VisibleRows.Select(static r => r.MemberId));
        f.Screen.StateFilter = null;
        f.Screen.ListFilter = s_list;
        Assert.Equal([s_binh, s_an], f.Screen.VisibleRows.Select(static r => r.MemberId));
    }

    [Fact]
    public async Task Choices_FollowTheRight()
    {
        Fixture manager = await LoadedAsync();
        Assert.Equal([AgentAvailability.Available, AgentAvailability.Away], manager.Screen.ChoicesFor(Row(manager, s_binh)));
        Assert.False(manager.Screen.CannotLiftOwnLock(Row(manager, s_binh)));

        Fixture self = await LoadedAsync(AdminPermissions.ConversationRead, AdminPermissions.MemberRead);
        Assert.Equal([AgentAvailability.Available], self.Screen.ChoicesFor(Row(self, s_self)));
        Assert.Empty(self.Screen.ChoicesFor(Row(self, s_an)));
        Assert.False(await self.Screen.RequestChangeAsync(s_an, AgentAvailability.Away));
        _ = await self.Routing.DidNotReceive().SetAgentAvailabilityAsync(Arg.Any<Guid>(), Arg.Any<AgentAvailability>(), Arg.Any<CancellationToken>());

        Fixture locked = new(AdminPermissions.ConversationRead);
        locked.Agents[0] = new(s_self, AgentAvailability.Locked, true, 0);
        await locked.Screen.LoadAsync();
        Assert.Empty(locked.Screen.ChoicesFor(Row(locked, s_self)));
        Assert.True(locked.Screen.CannotLiftOwnLock(Row(locked, s_self)));
        Assert.True(locked.Screen.NamesUnavailable);
        Assert.Equal(0, FakeMemberDirectory.Searches(locked.Members));

        Fixture none = await LoadedAsync(AdminPermissions.MemberRead);
        Assert.Empty(none.Screen.ChoicesFor(Row(none, s_self)));
    }

    [Fact]
    public async Task Change_LeavingNobody_WaitsForConfirmation()
    {
        Fixture f = await LoadedAsync();

        Assert.False(await f.Screen.RequestChangeAsync(s_an, AgentAvailability.Away));
        Assert.Equivalent(new AvailabilityChange([s_an], AgentAvailability.Away, AvailabilityRisk.Nobody), f.Screen.Pending, strict: true);
        _ = await f.Routing.DidNotReceive().SetAgentAvailabilityAsync(Arg.Any<Guid>(), Arg.Any<AgentAvailability>(), Arg.Any<CancellationToken>());
        f.Screen.CancelPending();
        Assert.False(await f.Screen.ConfirmAsync());

        _ = await f.Screen.RequestChangeAsync(s_an, AgentAvailability.Away);
        Assert.True(await f.Screen.ConfirmAsync());

        _ = await f.Routing.Received(1).SetAgentAvailabilityAsync(s_an, AgentAvailability.Away, Arg.Any<CancellationToken>());
        Assert.Null(f.Screen.Pending);
        Assert.Equal(AgentAvailability.Away, Row(f, s_an).State);
        Assert.True(f.Screen.NobodyReady);
    }

    [Fact]
    public async Task Change_LeavingSomebody_IsSentAtOnce()
    {
        Fixture f = await LoadedAsync();

        Assert.True(await f.Screen.RequestChangeAsync(s_binh, AgentAvailability.Away));

        Assert.Null(f.Screen.Pending);
        Assert.Equal(AgentAvailability.Away, Row(f, s_binh).State);
    }

    [Theory]
    [InlineData(OpStatus.Forbidden, "Availability_Error_Forbidden")]
    [InlineData(OpStatus.NotFound, "Availability_Error_MemberGone")]
    [InlineData(OpStatus.RateLimited, "Error_RateLimited")]
    public async Task Change_Refused_ExplainsAndReadsAgain(OpStatus status, string key)
    {
        Fixture f = await LoadedAsync();
        _ = f.Routing.SetAgentAvailabilityAsync(s_binh, AgentAvailability.Available, Arg.Any<CancellationToken>()).Returns(Task.FromResult(status));

        Assert.False(await f.Screen.RequestChangeAsync(s_binh, AgentAvailability.Available));

        Assert.Equal(key, f.Screen.ChangeErrorKey);
        Assert.Equal(AgentAvailability.Locked, Row(f, s_binh).State);
        _ = await f.Routing.Received(2).ListAgentAvailabilityAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Change_Failed_ShowsNetworkError()
    {
        Fixture f = await LoadedAsync();
        _ = f.Routing.SetAgentAvailabilityAsync(s_binh, AgentAvailability.Away, Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException());

        Assert.False(await f.Screen.RequestChangeAsync(s_binh, AgentAvailability.Away));

        Assert.Equal(ScreenErrors.Network, f.Screen.ChangeErrorKey);
    }

    [Fact]
    public async Task IsLoading_CoversTheWholeFirstReading_AlsoWhenAskedAgainMeanwhile_AndNoLaterOne()
    {
        Fixture f = new();
        TaskCompletionSource<(OpStatus, IReadOnlyList<AdminMemberSnapshot>)> first = new();
        TaskCompletionSource<(OpStatus, IReadOnlyList<AdminMemberSnapshot>)> second = new();
        TaskCompletionSource<(OpStatus, IReadOnlyList<AdminMemberSnapshot>)> later = new();
        _ = f.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(first.Task, second.Task, later.Task);

        Task load = f.Screen.LoadAsync();
        Task again = f.Screen.LoadAsync();

        Assert.True(f.Screen.IsLoaded);
        Assert.True(f.Screen.IsLoading);

        first.SetResult((OpStatus.Ok, []));
        await load.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(f.Screen.IsLoading);

        second.SetResult((OpStatus.Ok, []));
        await again.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.False(f.Screen.IsLoading);

        // What was read stays on screen while it is read again.
        Task refresh = f.Screen.LoadAsync();
        Assert.False(f.Screen.IsLoading);
        later.SetResult((OpStatus.Ok, []));
        await refresh.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task Reload_KeepsTheLastAnswer_UntilEveryListIsReadAgain()
    {
        Fixture f = new();
        f.Agents[0] = new(s_self, AgentAvailability.Available, true, 0);
        f.AccountsAre(s_list, s_second);
        f.PoolIs(s_list, OnlinePolicy.IgnoreOnline, 0, s_an);
        f.PoolIs(s_second, OnlinePolicy.IgnoreOnline, 0, s_binh);
        await f.Screen.LoadAsync();
        (int ready, int online) = (f.Screen.ReadyCount, f.Screen.ReadyOnlineCount);
        Assert.Equal(1, ready);
        Assert.True(Row(f, s_self).OnNoList);

        // An has moved from the first list to the second, and the second is still out.
        f.PoolIs(s_list, OnlinePolicy.IgnoreOnline, 0, s_binh);
        TaskCompletionSource<GetRoutingSettingsOutcome> held = new();
        _ = f.Routing.GetRoutingSettingsAsync(s_second, Arg.Any<CancellationToken>()).Returns(held.Task);
        Task reload = f.Screen.LoadAsync();

        Assert.False(f.Screen.ListsIncomplete);
        Assert.False(f.Screen.IsLoading);
        Assert.Equal((ready, online), (f.Screen.ReadyCount, f.Screen.ReadyOnlineCount));
        Assert.True(Row(f, s_self).OnNoList);
        Assert.False(Row(f, s_an).OnNoList);

        // What a change would leave cannot be told from lists that are still out.
        Assert.False(await f.Screen.RequestChangeAsync(s_an, AgentAvailability.Away));
        Assert.Equal(AvailabilityRisk.Unknown, f.Screen.Pending?.Risk);
        f.Screen.CancelPending();

        held.SetResult(new GetRoutingSettingsOutcome(OpStatus.Ok, new RoutingSettingsSnapshot { ChannelAccountId = s_second, Agents = [new(s_self, 1, 0)] }));
        await reload.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(Row(f, s_an).OnNoList);
        Assert.False(Row(f, s_self).OnNoList);
        Assert.False(f.Screen.ListsIncomplete);
    }

    [Fact]
    public async Task Reload_WithAListThatFails_SaysIncompleteOnlyOnceItHasEnded()
    {
        Fixture f = await LoadedAsync();
        TaskCompletionSource<GetRoutingSettingsOutcome> held = new();
        _ = f.Routing.GetRoutingSettingsAsync(s_list, Arg.Any<CancellationToken>()).Returns(held.Task);
        Task reload = f.Screen.LoadAsync();
        Assert.False(f.Screen.ListsIncomplete);

        held.SetException(new TimeoutException());
        await reload.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(f.Screen.ListsIncomplete);

        // Nor while a later reload is still trying.
        held = new();
        _ = f.Routing.GetRoutingSettingsAsync(s_list, Arg.Any<CancellationToken>()).Returns(held.Task);
        reload = f.Screen.LoadAsync();
        Assert.False(f.Screen.ListsIncomplete);
        held.SetException(new TimeoutException());
        await reload.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(f.Screen.ListsIncomplete);
    }

    [Fact]
    public async Task Load_Refused_ShowsTheReason()
    {
        Fixture f = new();
        _ = f.Routing.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListAgentAvailabilityOutcome(OpStatus.Forbidden, [])));

        await f.Screen.LoadAsync();

        Assert.False(f.Screen.IsLoaded);
        Assert.False(f.Screen.IsLoading);
        Assert.False(f.Screen.NobodyReady);
        Assert.Equal("Error_Forbidden", f.Screen.ErrorKey);
    }

    [Fact]
    public async Task Load_ListFails_ShowsWhatItHasAndRetryReadsOnlyTheRest()
    {
        Fixture f = new();
        f.AccountsAre(s_list, s_second);
        _ = f.Routing.GetRoutingSettingsAsync(s_second, Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException());

        await f.Screen.LoadAsync();

        Assert.True(f.Screen.ListsIncomplete);
        Assert.Equal(3, f.Screen.Rows.Count);
        _ = Assert.Single(f.Screen.Lists);

        f.PoolIs(s_second, OnlinePolicy.IgnoreOnline, 0, s_self);
        await f.Screen.RetryAsync();

        Assert.False(f.Screen.ListsIncomplete);
        Assert.Equal(2, f.Screen.Lists.Count);
        _ = await f.Routing.Received(1).GetRoutingSettingsAsync(s_list, Arg.Any<CancellationToken>());
        _ = await f.Routing.Received(1).ListAgentAvailabilityAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Events_ChangeOneRowWithoutARequest_AndAChangedListIsReadAgain()
    {
        Fixture f = await LoadedAsync();

        f.Pushed!(new(s_an, AgentAvailability.Away, false, 7));

        Assert.Equal(AgentAvailability.Away, Row(f, s_an).State);
        Assert.Equal(7, Row(f, s_an).Unreplied);
        _ = await f.Routing.Received(1).ListAgentAvailabilityAsync(Arg.Any<CancellationToken>());

        f.PoolIs(s_list, OnlinePolicy.IgnoreOnline, 0, s_self);
        f.ListPushed!(s_list);

        Assert.True(Row(f, s_an).OnNoList);
        _ = await f.Routing.Received(2).GetRoutingSettingsAsync(s_list, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Timer_ReadsTheAgentsAgain_ButNotWhileOffline()
    {
        Fixture f = await LoadedAsync();

        f.Time.Advance(TimeSpan.FromSeconds(60));
        _ = await f.Routing.Received(2).ListAgentAvailabilityAsync(Arg.Any<CancellationToken>());

        f.Screen.SetOffline(true);
        f.Time.Advance(TimeSpan.FromSeconds(60));
        _ = await f.Routing.Received(2).ListAgentAvailabilityAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reconnect_StaysStaleUntilReadAgain()
    {
        Fixture f = await LoadedAsync();
        _ = await f.Screen.RequestChangeAsync(s_an, AgentAvailability.Away);

        f.Screen.SetOffline(true);

        Assert.True(f.Screen.IsStale);
        Assert.False(f.Screen.NobodyReady);
        Assert.Null(f.Screen.Pending);
        Assert.Empty(f.Screen.ChoicesFor(Row(f, s_an)));

        f.Screen.SetOffline(false);
        Assert.True(f.Screen.IsStale);

        await f.Screen.LoadAsync();
        Assert.False(f.Screen.IsStale);
    }

    [Fact]
    public async Task Refresh_Failed_KeepsTheRowsAndSaysTheyMayBeOld()
    {
        Fixture f = await LoadedAsync();
        _ = f.Routing.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException());

        await f.Screen.RefreshAsync();

        Assert.True(f.Screen.IsStale);
        Assert.Equal(3, f.Screen.Rows.Count);
    }

    [Theory]
    [InlineData(false, MemberSearchSnapshot.MaxPageSize + 1, AgentBlocker.None)]
    [InlineData(false, MemberSearchSnapshot.MaxPageSize, AgentBlocker.Inactive)]
    [InlineData(true, MemberSearchSnapshot.MaxPageSize + 1, AgentBlocker.Inactive)]
    [InlineData(true, MemberReading.AdminListLimit, AgentBlocker.None)]
    public async Task Load_AgentMissingFromTheList_IsInactiveOnlyWhenTheListIsWhole(bool admin, int size, AgentBlocker expected)
    {
        Fixture f = admin ? new() : new("omnichannel.*", AdminPermissions.MemberRead);
        Guid outside = Guid.CreateVersion7();
        Guid[] ids = [.. Enumerable.Range(0, size).Select(static _ => Guid.CreateVersion7())];
        IReadOnlyList<OrganizationMemberSnapshot> basic = [.. ids.Select(static id => new OrganizationMemberSnapshot(id, "A", "a@example.test"))];
        IReadOnlyList<AdminMemberSnapshot> all = [.. ids.Select(static id => Admin(id, "A", MemberStatus.Active))];
        FakeMemberDirectory.Serve(f.Members, basic);
        _ = f.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, all)));
        f.Agents.Clear();
        f.Agents.Add(new(outside, AgentAvailability.Available, true, 0));
        f.PoolIs(s_list, OnlinePolicy.IgnoreOnline, 0, outside);

        await f.Screen.LoadAsync();

        bool unknown = expected == AgentBlocker.None;
        Assert.Equal(expected, Row(f, outside).Blocker);
        Assert.Equal(unknown ? 1 : 0, f.Screen.ReadyCount);
        Assert.Equal(unknown, f.Screen.SomeNamesMissing);
        Assert.Equal(unknown, f.Screen.ChoicesFor(Row(f, outside)).Count > 0);
        _ = await f.Members.Received(admin ? 1 : 0).ListMembersForAdminAsync(Arg.Any<CancellationToken>());
        Assert.Equal(admin ? 0 : 1, FakeMemberDirectory.Searches(f.Members));
    }

    [Fact]
    public async Task Load_AdminListNamesAnInactiveMember()
    {
        Fixture f = new();
        IReadOnlyList<AdminMemberSnapshot> all = [Admin(s_an, "Đặng An", MemberStatus.Disabled)];
        _ = f.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, all)));

        await f.Screen.LoadAsync();

        Assert.Equal("Đặng An", Row(f, s_an).Name);
        Assert.Equal(AgentBlocker.Inactive, Row(f, s_an).Blocker);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Load_Again_ReadsEveryListAgain(bool reconnect)
    {
        Fixture f = await LoadedAsync();
        f.PoolIs(s_list, OnlinePolicy.IgnoreOnline, 0, s_self);
        if (reconnect)
        {
            f.Screen.SetOffline(true);
            f.Screen.SetOffline(false);
        }

        await f.Screen.LoadAsync();

        Assert.True(Row(f, s_an).OnNoList);
        Assert.False(f.Screen.ListsIncomplete);
    }

    [Fact]
    public async Task ListEvent_ForAnAccountConnectedLater_ReadsIt()
    {
        Fixture f = await LoadedAsync();
        f.AccountsAre(s_list, s_second);
        f.PoolIs(s_second, OnlinePolicy.IgnoreOnline, 0, s_self);

        f.ListPushed!(s_second);

        Assert.Equal(2, f.Screen.Lists.Count);
        Assert.False(Row(f, s_self).OnNoList);
        Assert.False(f.Screen.ListsIncomplete);
    }

    [Fact]
    public async Task ListEvents_DuringARead_CauseOneMoreRoundAfterAPause()
    {
        Fixture f = await LoadedAsync();
        TaskCompletionSource<GetRoutingSettingsOutcome> held = new();
        _ = f.Routing.GetRoutingSettingsAsync(s_list, Arg.Any<CancellationToken>()).Returns(held.Task);

        f.ListPushed!(s_list);
        f.ListPushed!(s_list);
        f.ListPushed!(s_list);
        f.PoolIs(s_list, OnlinePolicy.IgnoreOnline, 0, s_self);
        held.SetResult(new GetRoutingSettingsOutcome(OpStatus.Ok, new RoutingSettingsSnapshot { ChannelAccountId = s_list }));

        Assert.False(f.Screen.ListsIncomplete);
        _ = await f.Accounts.Received(2).ListChannelAccountsAsync(Arg.Any<CancellationToken>());
        TaskCompletionSource read = new();
        f.Screen.Changed += () =>
        {
            if (!Row(f, s_self).OnNoList)
            {
                _ = read.TrySetResult();
            }
        };

        // The loop reaches its pause on another thread, so the clock is moved until the next round is seen.
        for (int i = 0; i < 3000 && !read.Task.IsCompleted; i++)
        {
            f.Time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(10).ConfigureAwait(true);
        }

        await read.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        Assert.False(Row(f, s_self).OnNoList);
        _ = await f.Accounts.Received(3).ListChannelAccountsAsync(Arg.Any<CancellationToken>());
        _ = await f.Routing.Received(3).GetRoutingSettingsAsync(s_list, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ListEvent_WhileAWholeAnswerIsShown_KeepsItWithoutAWarning()
    {
        Fixture f = await LoadedAsync();
        (int ready, int online) = (f.Screen.ReadyCount, f.Screen.ReadyOnlineCount);
        TaskCompletionSource<GetRoutingSettingsOutcome> held = new();
        _ = f.Routing.GetRoutingSettingsAsync(s_list, Arg.Any<CancellationToken>()).Returns(held.Task);

        f.ListPushed!(s_list);

        Assert.False(f.Screen.ListsIncomplete);
        Assert.Equal((ready, online), (f.Screen.ReadyCount, f.Screen.ReadyOnlineCount));
        Assert.True(Row(f, s_self).OnNoList);
        Assert.False(Row(f, s_an).OnNoList);

        // What a change would leave cannot be told from a list that is still out.
        Assert.False(await f.Screen.RequestChangeAsync(s_an, AgentAvailability.Away));
        Assert.Equal(AvailabilityRisk.Unknown, f.Screen.Pending?.Risk);
        f.Screen.CancelPending();

        await AnswerAsync(() => held.SetResult(new GetRoutingSettingsOutcome(OpStatus.Ok, new RoutingSettingsSnapshot { ChannelAccountId = s_list, Agents = [new(s_self, 1, 0)] })));

        Assert.False(f.Screen.ListsIncomplete);
        Assert.False(Row(f, s_self).OnNoList);
        Assert.True(Row(f, s_an).OnNoList);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ListEvent_WhoseReadFails_SaysIncomplete_AndKeepsSayingItThroughTheNextOne(bool refused)
    {
        Fixture f = await LoadedAsync();
        TaskCompletionSource<GetRoutingSettingsOutcome> held = new();
        _ = f.Routing.GetRoutingSettingsAsync(s_list, Arg.Any<CancellationToken>()).Returns(held.Task);
        int changes = 0;
        f.ListPushed!(s_list);
        f.Screen.Changed += () => changes++;

        if (refused)
        {
            await AnswerAsync(() => held.SetResult(new GetRoutingSettingsOutcome(OpStatus.RateLimited, new RoutingSettingsSnapshot())));
        }
        else
        {
            await AnswerAsync(() => held.SetException(new TimeoutException()));
        }

        Assert.True(f.Screen.ListsIncomplete);
        Assert.NotEqual(0, changes);

        // A list is missing now: the next event has no whole answer to keep.
        held = new();
        _ = f.Routing.GetRoutingSettingsAsync(s_list, Arg.Any<CancellationToken>()).Returns(held.Task);
        f.ListPushed!(s_list);
        Assert.True(f.Screen.ListsIncomplete);
        await AnswerAsync(() => held.SetResult(new GetRoutingSettingsOutcome(OpStatus.Ok, new RoutingSettingsSnapshot { ChannelAccountId = s_list })));
        Assert.False(f.Screen.ListsIncomplete);
    }

    [Fact]
    public async Task ListEventRead_FailingWhileANewerReadingIsOnItsWay_LeavesTheEndToThatReading()
    {
        Fixture f = await LoadedAsync();
        TaskCompletionSource<GetRoutingSettingsOutcome> held = new();
        _ = f.Routing.GetRoutingSettingsAsync(s_list, Arg.Any<CancellationToken>()).Returns(held.Task);
        f.ListPushed!(s_list);
        TaskCompletionSource<(OpStatus, IReadOnlyList<AdminMemberSnapshot>)> names = new();
        _ = f.Members.ListMembersForAdminAsync(Arg.Any<CancellationToken>()).Returns(names.Task);
        Task reload = f.Screen.LoadAsync();

        await AnswerAsync(() => held.SetException(new TimeoutException()));
        Assert.False(f.Screen.ListsIncomplete);

        f.PoolIs(s_list, OnlinePolicy.IgnoreOnline, 0, s_self);
        names.SetResult((OpStatus.Ok, []));
        await reload.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.False(f.Screen.ListsIncomplete);
        Assert.False(Row(f, s_self).OnNoList);
    }

    [Fact]
    public async Task ListEventRead_FailingAfterANewerReadingFailed_SaysIncomplete()
    {
        Fixture f = await LoadedAsync();
        TaskCompletionSource<GetRoutingSettingsOutcome> held = new();
        _ = f.Routing.GetRoutingSettingsAsync(s_list, Arg.Any<CancellationToken>()).Returns(held.Task);
        f.ListPushed!(s_list);
        _ = f.Routing.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException());
        await f.Screen.LoadAsync();

        await AnswerAsync(() => held.SetException(new TimeoutException()));

        Assert.True(f.Screen.ListsIncomplete);
    }

    [Theory]
    [InlineData(RoutingMode.RoundRobin, 0)]
    [InlineData(RoutingMode.LoadBalanced, 0)]
    [InlineData(RoutingMode.Manual, 1)]
    [InlineData(RoutingMode.SelfClaim, 1)]
    public async Task Load_EmptyList_CountsPeopleOnlyWhenTheListIsNotSharedByItself(RoutingMode mode, int ready)
    {
        Fixture f = new();
        f.ListIs(s_list, mode);

        await f.Screen.LoadAsync();

        Assert.Equal(ready, f.Screen.ReadyCount);
    }

    [Fact]
    public async Task Load_ManualListDoesNotMakeUpForAnAutomaticOneThatBlocks()
    {
        Fixture f = new();
        f.Agents[1] = new(s_an, AgentAvailability.Available, false, 0);
        f.PoolIs(s_list, OnlinePolicy.OnlineOnly, 0, s_an);
        f.ListIs(s_second, RoutingMode.Manual, s_an);
        f.AccountsAre(s_list, s_second);

        await f.Screen.LoadAsync();

        Assert.Equal(AgentBlocker.Offline, Row(f, s_an).Blocker);
    }

    [Fact]
    public async Task Change_LeavingOneChannelEmpty_AsksAndNamesIt()
    {
        Fixture f = new();
        f.Agents[0] = new(s_self, AgentAvailability.Available, true, 0);
        f.PoolIs(s_second, OnlinePolicy.IgnoreOnline, 0, s_self);
        f.AccountsAre(s_list, s_second);
        await f.Screen.LoadAsync();

        Assert.False(await f.Screen.RequestChangeAsync(s_an, AgentAvailability.Away));

        Assert.Equivalent(new AvailabilityChange([s_an], AgentAvailability.Away, AvailabilityRisk.ListEmpty, "Kênh"), f.Screen.Pending, strict: true);
    }

    [Fact]
    public async Task Change_WithListsNotAllRead_Asks()
    {
        Fixture f = new();
        _ = f.Routing.GetRoutingSettingsAsync(s_list, Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException());
        await f.Screen.LoadAsync();

        Assert.False(await f.Screen.RequestChangeAsync(s_binh, AgentAvailability.Away));

        Assert.Equal(AvailabilityRisk.Unknown, f.Screen.Pending!.Risk);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Event_WhileTheListReplyTravels_IsNotOverwritten(bool overlappedByRefresh)
    {
        Fixture f = await LoadedAsync();
        TaskCompletionSource<ListAgentAvailabilityOutcome> held = new();
        _ = f.Routing.ListAgentAvailabilityAsync(Arg.Any<CancellationToken>()).Returns(held.Task);
        ListAgentAvailabilityOutcome old = new(OpStatus.Ok, [.. f.Agents]);
        Task reading = overlappedByRefresh ? f.Screen.LoadAsync() : f.Screen.RefreshAsync();

        f.Pushed!(new(s_an, AgentAvailability.Locked, true, 2));
        await f.Screen.RefreshAsync();
        held.SetResult(old);
        await reading.ConfigureAwait(true);

        Assert.Equal(AgentAvailability.Locked, Row(f, s_an).State);
        _ = await f.Routing.Received(2).ListAgentAvailabilityAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UnknownId_ReadsNamesOnce_AndTheRefreshReadsThemAgain()
    {
        Fixture f = await LoadedAsync();
        Guid late = Guid.CreateVersion7();

        f.Pushed!(new(late, AgentAvailability.Available, true, 0));
        f.Pushed!(new(late, AgentAvailability.Away, true, 0));

        _ = await f.Members.Received(2).ListMembersForAdminAsync(Arg.Any<CancellationToken>());
        await f.Screen.RefreshAsync();
        _ = await f.Members.Received(3).ListMembersForAdminAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Names_WithoutTheRight_CannotBeAskedForAgain()
    {
        Fixture f = await LoadedAsync(AdminPermissions.ConversationRead);

        Assert.True(f.Screen.NamesUnavailable);
        Assert.True(f.Screen.NamesForbidden);
        Fixture manager = await LoadedAsync();
        Assert.False(manager.Screen.NamesForbidden);
    }

    [Fact]
    public async Task Dispose_StopsTheRefresh()
    {
        Fixture f = await LoadedAsync();

        f.Screen.Dispose();
        f.Time.Advance(TimeSpan.FromSeconds(120));

        _ = await f.Routing.Received(1).ListAgentAvailabilityAsync(Arg.Any<CancellationToken>());
    }
}
