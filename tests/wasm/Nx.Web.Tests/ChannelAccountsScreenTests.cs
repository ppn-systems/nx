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
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Linking;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

public sealed class ChannelAccountsScreenTests
{
    private static ChannelAccountsScreen NewScreen(IChannelAccountSocketClient? client, FakeTimeProvider time, bool can = true)
        => new(() => client, node => can && node == AdminPermissions.ChannelAccountManage, time);

    [Fact]
    public async Task Load_Ok_SortsNeedsReloginFirst()
    {
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts(
            ChannelTestSupport.Account("Beta", ChannelAccountState.Active),
            ChannelTestSupport.Account("alpha", ChannelAccountState.Active),
            ChannelTestSupport.Account("Zed", ChannelAccountState.NeedsRelogin));
        using ChannelAccountsScreen screen = NewScreen(client, new FakeTimeProvider());

        await screen.SyncAsync();

        Assert.Equal(["Zed", "alpha", "Beta"], screen.Rows.Select(r => r.DisplayName));
        Assert.Equal(1, screen.AttentionCount);
        Assert.False(screen.IsLoading);
    }

    [Fact]
    public async Task Load_Forbidden_SetsForbiddenErrorAndKeepsRows()
    {
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts(ChannelTestSupport.Account("A", ChannelAccountState.Active));
        using ChannelAccountsScreen screen = NewScreen(client, new FakeTimeProvider());
        await screen.SyncAsync();
        _ = client.ListChannelAccountsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListChannelAccountsOutcome(OpStatus.Forbidden, [], false)));

        await screen.LoadAsync();

        Assert.Equal("Error_Forbidden", screen.ErrorKey);
        Assert.True(screen.IsForbidden);
        _ = Assert.Single(screen.Rows);
    }

    [Fact]
    public async Task StatusEvent_UpdatesRowAndAttentionCount()
    {
        ChannelAccountSnapshot a = ChannelTestSupport.Account("A", ChannelAccountState.Active);
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts(a);
        Action<ChannelAccountSnapshot>? callback = null;
        _ = client.SubscribeChannelAccountStatusChanges(Arg.Do<Action<ChannelAccountSnapshot>>(cb => callback = cb))
            .Returns(Substitute.For<IDisposable>());
        using ChannelAccountsScreen screen = NewScreen(client, new FakeTimeProvider());
        await screen.SyncAsync();
        int raised = 0;
        screen.Changed += () => raised++;

        callback!(a with { State = ChannelAccountState.NeedsRelogin, StateReason = "session_expired" });
        ChannelAccountSnapshot added = ChannelTestSupport.Account("B", ChannelAccountState.Active);
        callback(added);

        Assert.Equal(2, screen.Rows.Count);
        Assert.Equal(ChannelAccountState.NeedsRelogin, screen.Rows[0].State);
        Assert.Equal(1, screen.AttentionCount);
        Assert.True(raised >= 2);

        callback(a with { State = ChannelAccountState.Active });
        Assert.Equal(0, screen.AttentionCount);
    }

    [Fact]
    public async Task Poll_After60Seconds_ReloadsList()
    {
        FakeTimeProvider time = new();
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts(ChannelTestSupport.Account("A", ChannelAccountState.Active));
        using ChannelAccountsScreen screen = NewScreen(client, time);
        await screen.SyncAsync();
        _ = await client.Received(1).ListChannelAccountsAsync(Arg.Any<CancellationToken>());

        time.Advance(TimeSpan.FromSeconds(59));
        _ = await client.Received(1).ListChannelAccountsAsync(Arg.Any<CancellationToken>());
        time.Advance(TimeSpan.FromSeconds(1));

        _ = await client.Received(2).ListChannelAccountsAsync(Arg.Any<CancellationToken>());
        Assert.False(screen.IsLoading);
    }

    [Fact]
    public async Task Sync_WithoutPermission_ClearsRowsAndSubscribesNothing()
    {
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts(ChannelTestSupport.Account("A", ChannelAccountState.NeedsRelogin));
        bool can = true;
        using ChannelAccountsScreen screen = new(() => client, _ => can, new FakeTimeProvider());
        await screen.SyncAsync();
        Assert.Equal(1, screen.AttentionCount);

        can = false;
        await screen.SyncAsync();

        Assert.Empty(screen.Rows);
        Assert.Equal(0, screen.AttentionCount);

        IChannelAccountSocketClient other = ChannelTestSupport.ClientWithAccounts();
        using ChannelAccountsScreen denied = NewScreen(other, new FakeTimeProvider(), can: false);
        await denied.SyncAsync();
        _ = other.DidNotReceive().SubscribeChannelAccountStatusChanges(Arg.Any<Action<ChannelAccountSnapshot>>());
        _ = await other.DidNotReceive().ListChannelAccountsAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Sync_NewClient_ResubscribesAndReloads()
    {
        IChannelAccountSocketClient first = ChannelTestSupport.ClientWithAccounts(ChannelTestSupport.Account("A", ChannelAccountState.Active));
        IChannelAccountSocketClient second = ChannelTestSupport.ClientWithAccounts(ChannelTestSupport.Account("B", ChannelAccountState.Active));
        IChannelAccountSocketClient current = first;
        IDisposable firstSub = Substitute.For<IDisposable>();
        _ = first.SubscribeChannelAccountStatusChanges(Arg.Any<Action<ChannelAccountSnapshot>>()).Returns(firstSub);
        using ChannelAccountsScreen screen = new(() => current, _ => true, new FakeTimeProvider());
        await screen.SyncAsync();
        await screen.SyncAsync();
        _ = await first.Received(1).ListChannelAccountsAsync(Arg.Any<CancellationToken>());

        current = second;
        await screen.SyncAsync();

        firstSub.Received(1).Dispose();
        _ = second.Received(1).SubscribeChannelAccountStatusChanges(Arg.Any<Action<ChannelAccountSnapshot>>());
        Assert.Equal("B", Assert.Single(screen.Rows).DisplayName);
    }

    [Fact]
    public async Task Sync_TheSameClientBackAfterNone_SubscribesAgain()
    {
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts(ChannelTestSupport.Account("A", ChannelAccountState.Active));
        IChannelAccountSocketClient? current = client;
        using ChannelAccountsScreen screen = new(() => current, _ => true, new FakeTimeProvider());
        await screen.SyncAsync();

        current = null;
        await screen.SyncAsync();
        Assert.Empty(screen.Rows);
        current = client;
        await screen.SyncAsync();

        _ = client.Received(2).SubscribeChannelAccountStatusChanges(Arg.Any<Action<ChannelAccountSnapshot>>());
        Assert.Equal("A", Assert.Single(screen.Rows).DisplayName);
    }

    [Fact]
    public async Task Disconnect_Ok_ReloadsAndDoesNotChangeStateLocally()
    {
        ChannelAccountSnapshot a = ChannelTestSupport.Account("A", ChannelAccountState.Active);
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts(a);
        using ChannelAccountsScreen screen = NewScreen(client, new FakeTimeProvider());
        await screen.SyncAsync();

        bool ok = await screen.DisconnectAsync(a);

        Assert.True(ok);
        _ = await client.Received(1).DisconnectChannelAccountAsync(a.ChannelAccountId, Arg.Any<CancellationToken>());
        _ = await client.Received(2).ListChannelAccountsAsync(Arg.Any<CancellationToken>());
        Assert.Equal(ChannelAccountState.Active, Assert.Single(screen.Rows).State);

        _ = client.DisconnectChannelAccountAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Forbidden));
        Assert.False(await screen.DisconnectAsync(a));
        Assert.Equal("Error_Forbidden", screen.ErrorKey);
    }

    [Theory]
    [InlineData(ChannelAccountState.Connecting, false)]
    [InlineData(ChannelAccountState.Active, false)]
    [InlineData(ChannelAccountState.Degraded, true)]
    [InlineData(ChannelAccountState.NeedsRelogin, false)]
    [InlineData(ChannelAccountState.Disabled, false)]
    public void CanReconnect_OnlyWhenDegraded(ChannelAccountState state, bool expected)
        => Assert.Equal(expected, ChannelAccountsScreen.CanReconnect(ChannelTestSupport.Account("A", state)));

    [Fact]
    public void CanRelogin_OnlyForAQrLinkedAccountThatNeedsIt()
    {
        ChannelAccountSnapshot needs = ChannelTestSupport.Account("A", ChannelAccountState.NeedsRelogin);
        ChannelAccountSnapshot active = ChannelTestSupport.Account("A", ChannelAccountState.Active);
        ChannelAccountSnapshot facebook = ChannelTestSupport.Account("P", ChannelAccountState.NeedsRelogin, kind: ChannelKind.FacebookPage);

        Assert.True(ChannelAccountsScreen.CanRelogin(needs));
        Assert.False(ChannelAccountsScreen.CanRelogin(active));
        Assert.False(ChannelAccountsScreen.CanRelogin(facebook));
        Assert.False(ChannelAccountsScreen.CanDisconnect(ChannelTestSupport.Account("A", ChannelAccountState.Disabled)));
        Assert.True(ChannelAccountsScreen.CanDisconnect(active));
    }

    [Fact]
    public void StateBadge_UnknownValue_IsNeutralUnknown()
    {
        Assert.Equal(("neutral", "Channels_State_Unknown"), ChannelAccountsScreen.StateBadge((ChannelAccountState)99));
        Assert.Equal(("danger", "Channels_State_NeedsRelogin"), ChannelAccountsScreen.StateBadge(ChannelAccountState.NeedsRelogin));
        Assert.Equal(("success", "Channels_State_Active"), ChannelAccountsScreen.StateBadge(ChannelAccountState.Active));
    }

    [Fact]
    public void ReasonKey_UnknownCode_IsOther()
    {
        Assert.Null(ChannelAccountsScreen.ReasonKey(string.Empty));
        Assert.Equal("Channels_Reason_session_expired", ChannelAccountsScreen.ReasonKey("session_expired"));
        Assert.Equal("Channels_Reason_Other", ChannelAccountsScreen.ReasonKey("<script>alert(1)</script>"));
    }

    private static ListChannelAccountsOutcome Ok(params ChannelAccountSnapshot[] accounts) => new(OpStatus.Ok, accounts, true);

    // Answers the first call at once with `first`; every later call returns the next gate in order.
    private static (IChannelAccountSocketClient Client, List<TaskCompletionSource<ListChannelAccountsOutcome>> Gates) GatedClient(
        params ChannelAccountSnapshot[] first)
    {
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts(first);
        GateList gates = [];
        int calls = 0;
        _ = client.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(_ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                return Task.FromResult(Ok(first));
            }

            TaskCompletionSource<ListChannelAccountsOutcome> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            gates.AddGate(gate);
            return gate.Task;
        });
        return (client, gates);
    }

    [Fact]
    public async Task Poll_ResponseStartedBeforePush_DoesNotRevertPushedRow()
    {
        FakeTimeProvider time = new();
        ChannelAccountSnapshot x = ChannelTestSupport.Account("X", ChannelAccountState.Active);
        (IChannelAccountSocketClient client, List<TaskCompletionSource<ListChannelAccountsOutcome>> gates) = GatedClient(x);
        Action<ChannelAccountSnapshot>? callback = null;
        _ = client.SubscribeChannelAccountStatusChanges(Arg.Do<Action<ChannelAccountSnapshot>>(cb => callback = cb))
            .Returns(Substitute.For<IDisposable>());
        using ChannelAccountsScreen screen = NewScreen(client, time);
        await screen.SyncAsync();
        time.Advance(TimeSpan.FromSeconds(60));
        callback!(x with { State = ChannelAccountState.NeedsRelogin });

        await CompleteAsync(screen, gates[0], Ok(x));

        Assert.Equal(ChannelAccountState.NeedsRelogin, Assert.Single(screen.Rows).State);
        Assert.Equal(1, screen.AttentionCount);
    }

    [Fact]
    public async Task Poll_ResponseStartedAfterPush_AppliesServerState()
    {
        FakeTimeProvider time = new();
        ChannelAccountSnapshot x = ChannelTestSupport.Account("X", ChannelAccountState.Active);
        (IChannelAccountSocketClient client, List<TaskCompletionSource<ListChannelAccountsOutcome>> gates) = GatedClient(x);
        Action<ChannelAccountSnapshot>? callback = null;
        _ = client.SubscribeChannelAccountStatusChanges(Arg.Do<Action<ChannelAccountSnapshot>>(cb => callback = cb))
            .Returns(Substitute.For<IDisposable>());
        using ChannelAccountsScreen screen = NewScreen(client, time);
        await screen.SyncAsync();
        callback!(x with { State = ChannelAccountState.NeedsRelogin });

        time.Advance(TimeSpan.FromSeconds(60));
        await CompleteAsync(screen, gates[0], Ok(x));

        Assert.Equal(ChannelAccountState.Active, Assert.Single(screen.Rows).State);
        Assert.Equal(0, screen.AttentionCount);
    }

    [Fact]
    public async Task Poll_WhileLoadInFlight_DoesNotStartSecondRequest()
    {
        FakeTimeProvider time = new();
        (IChannelAccountSocketClient client, List<TaskCompletionSource<ListChannelAccountsOutcome>> gates) =
            GatedClient(ChannelTestSupport.Account("X", ChannelAccountState.Active));
        using ChannelAccountsScreen screen = NewScreen(client, time);
        await screen.SyncAsync();

        time.Advance(TimeSpan.FromSeconds(60));
        time.Advance(TimeSpan.FromSeconds(60));

        _ = await client.Received(2).ListChannelAccountsAsync(Arg.Any<CancellationToken>());
        await CompleteAsync(screen, gates[0], Ok());
    }

    [Fact]
    public async Task LoadAsync_WhileLoadInFlight_RunsExactlyOneFollowUp()
    {
        FakeTimeProvider time = new();
        (IChannelAccountSocketClient client, List<TaskCompletionSource<ListChannelAccountsOutcome>> gates) =
            GatedClient(ChannelTestSupport.Account("X", ChannelAccountState.Active));
        using ChannelAccountsScreen screen = NewScreen(client, time);
        await screen.SyncAsync();
        Task running = screen.LoadAsync();
        Task second = screen.LoadAsync();
        Task third = screen.LoadAsync();
        _ = await client.Received(2).ListChannelAccountsAsync(Arg.Any<CancellationToken>());

        gates[0].SetResult(Ok());
        await WaitForGates(gates, 2);
        Assert.False(second.IsCompleted);
        Assert.False(third.IsCompleted);
        gates[1].SetResult(Ok());

        await Task.WhenAll(running, second, third).WaitAsync(TimeSpan.FromSeconds(10));
        _ = await client.Received(3).ListChannelAccountsAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Response_FromReplacedClient_IsDiscarded()
    {
        FakeTimeProvider time = new();
        IChannelAccountSocketClient a = ChannelTestSupport.ClientWithAccounts();
        TaskCompletionSource<ListChannelAccountsOutcome> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = a.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(_ => gate.Task);
        IChannelAccountSocketClient b = ChannelTestSupport.ClientWithAccounts(ChannelTestSupport.Account("FromB", ChannelAccountState.Active));
        IChannelAccountSocketClient current = a;
        using ChannelAccountsScreen screen = new(() => current, node => node == AdminPermissions.ChannelAccountManage, time);

        Task syncA = screen.SyncAsync();
        current = b;
        Task syncB = screen.SyncAsync();
        gate.SetResult(Ok(ChannelTestSupport.Account("Stale", ChannelAccountState.Active)));

        await Task.WhenAll(syncA, syncB).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(["FromB"], screen.Rows.Select(r => r.DisplayName));
        Assert.False(screen.IsLoading);
    }

    [Fact]
    public async Task Poll_RequestThrowsTaskCanceled_SetsNetworkErrorAndKeepsRows()
    {
        FakeTimeProvider time = new();
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts(ChannelTestSupport.Account("A", ChannelAccountState.Active));
        using ChannelAccountsScreen screen = NewScreen(client, time);
        await screen.SyncAsync();
        _ = client.ListChannelAccountsAsync(Arg.Any<CancellationToken>())
            .Returns<Task<ListChannelAccountsOutcome>>(_ => throw new TaskCanceledException());

        TaskCompletionSource failed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        screen.Changed += () =>
        {
            if (screen.ErrorKey is not null)
            {
                _ = failed.TrySetResult();
            }
        };

        time.Advance(TimeSpan.FromSeconds(60));
        await failed.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.NotNull(screen.ErrorKey);
        Assert.Equal("Error_Network", screen.ErrorKey);
        Assert.False(screen.IsLoading);
        _ = Assert.Single(screen.Rows);
    }

    [Fact]
    public async Task Connected_ReloadThrowsTaskCanceled_KeepsRowsAndPhaseConnected()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 3, 10, 8, 0, 0, TimeSpan.Zero));
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts(ChannelTestSupport.Account("A", ChannelAccountState.Active));
        Action<QrLoginSnapshot>? emit = null;
        Guid loginId = Guid.CreateVersion7();
        _ = client.SubscribeQrLoginUpdated(Arg.Do<Action<QrLoginSnapshot>>(cb => emit = cb)).Returns(Substitute.For<IDisposable>());
        _ = client.StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new StartQrLoginOutcome(OpStatus.Ok, loginId)));
        _ = client.CancelQrLoginAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        using ChannelAccountsScreen screen = NewScreen(client, time);
        await screen.SyncAsync();
        screen.QrLogin.Open(ChannelKind.ZaloPersonal, Guid.Empty, string.Empty);
        screen.QrLogin.Acknowledged = true;
        await screen.QrLogin.StartAsync();
        _ = client.ListChannelAccountsAsync(Arg.Any<CancellationToken>())
            .Returns<Task<ListChannelAccountsOutcome>>(_ => throw new TaskCanceledException());

        emit!(new QrLoginSnapshot(loginId, QrLoginStatus.Connected, string.Empty, 0, Guid.Empty, "Zalo Shop"));

        Assert.Equal(QrLoginPhase.Connected, screen.QrLogin.Phase);
        _ = Assert.Single(screen.Rows);
    }

    // Like GatedClient, but a pending request honours the token it was sent with, the way the real client does.
    private static (IChannelAccountSocketClient Client, List<TaskCompletionSource<ListChannelAccountsOutcome>> Gates) TokenAwareGatedClient(
        params ChannelAccountSnapshot[] first)
    {
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts(first);
        GateList gates = [];
        int calls = 0;
        _ = client.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(call =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                return Task.FromResult(Ok(first));
            }

            TaskCompletionSource<ListChannelAccountsOutcome> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            gates.AddGate(gate);
            return gate.Task.WaitAsync(call.Arg<CancellationToken>());
        });
        return (client, gates);
    }

    /// <summary>Gate list whose additions are signalled, so tests await "gate n was created" instead of polling the count.</summary>
    private sealed class GateList : List<TaskCompletionSource<ListChannelAccountsOutcome>>
    {
        private readonly Lock _sync = new();
        private readonly List<(int Target, TaskCompletionSource Source)> _waiters = [];

        public void AddGate(TaskCompletionSource<ListChannelAccountsOutcome> gate)
        {
            List<TaskCompletionSource> ready = [];
            lock (this._sync)
            {
                this.Add(gate);
                for (int i = this._waiters.Count - 1; i >= 0; i--)
                {
                    if (this._waiters[i].Target <= this.Count)
                    {
                        ready.Add(this._waiters[i].Source);
                        this._waiters.RemoveAt(i);
                    }
                }
            }

            foreach (TaskCompletionSource source in ready)
            {
                _ = source.TrySetResult();
            }
        }

        public Task WaitForAsync(int count)
        {
            TaskCompletionSource source = new(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (this._sync)
            {
                if (this.Count >= count)
                {
                    return Task.CompletedTask;
                }

                this._waiters.Add((count, source));
            }

            return source.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    private static Task WaitForGates(List<TaskCompletionSource<ListChannelAccountsOutcome>> gates, int count)
        => ((GateList)gates).WaitForAsync(count);

    [Fact]
    public async Task LoadAsync_CallerArrivingDuringFollowUp_GetsItsOwnLaterLoad()
    {
        FakeTimeProvider time = new();
        (IChannelAccountSocketClient client, List<TaskCompletionSource<ListChannelAccountsOutcome>> gates) =
            GatedClient(ChannelTestSupport.Account("X", ChannelAccountState.Active));
        using ChannelAccountsScreen screen = NewScreen(client, time);
        await screen.SyncAsync();
        Task running = screen.LoadAsync();
        Task second = screen.LoadAsync();

        gates[0].SetResult(Ok());
        await WaitForGates(gates, 2);
        Task third = screen.LoadAsync();
        Assert.False(third.IsCompleted);
        gates[1].SetResult(Ok());
        await WaitForGates(gates, 3);
        await second.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(third.IsCompleted);
        gates[2].SetResult(Ok());

        await Task.WhenAll(running, third).WaitAsync(TimeSpan.FromSeconds(10));
        _ = await client.Received(4).ListChannelAccountsAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LoadAsync_FollowUpTransportFailure_SetsNetworkErrorForAllWaiters()
    {
        FakeTimeProvider time = new();
        (IChannelAccountSocketClient client, List<TaskCompletionSource<ListChannelAccountsOutcome>> gates) =
            GatedClient(ChannelTestSupport.Account("X", ChannelAccountState.Active));
        using ChannelAccountsScreen screen = NewScreen(client, time);
        await screen.SyncAsync();
        Task running = screen.LoadAsync();
        Task second = screen.LoadAsync();

        gates[0].SetResult(Ok(ChannelTestSupport.Account("X", ChannelAccountState.Active)));
        await WaitForGates(gates, 2);
        gates[1].SetException(new System.Net.Http.HttpRequestException("down"));

        await Task.WhenAll(running, second).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Error_Network", screen.ErrorKey);
        Assert.Equal(["X"], screen.Rows.Select(r => r.DisplayName));
    }

    [Fact]
    public async Task LoadAsync_NoToken_BehavesAsBefore()
    {
        FakeTimeProvider time = new();
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts(ChannelTestSupport.Account("X", ChannelAccountState.Active));
        using ChannelAccountsScreen screen = NewScreen(client, time);

        await screen.LoadAsync();

        Assert.Equal(["X"], screen.Rows.Select(r => r.DisplayName));
    }

    [Fact]
    public async Task LoadAsync_FirstCallerCancels_LaterCallerStillGetsFollowUp()
    {
        FakeTimeProvider time = new();
        (IChannelAccountSocketClient client, List<TaskCompletionSource<ListChannelAccountsOutcome>> gates) =
            TokenAwareGatedClient(ChannelTestSupport.Account("X", ChannelAccountState.Active));
        using ChannelAccountsScreen screen = NewScreen(client, time);
        await screen.SyncAsync();
        using CancellationTokenSource first = new();
        Task t1 = screen.LoadAsync(first.Token);
        Task t2 = screen.LoadAsync();

        await first.CancelAsync();
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => t1);
        Assert.False(t2.IsCompleted);
        gates[0].SetResult(Ok(ChannelTestSupport.Account("Old", ChannelAccountState.Active)));
        await WaitForGates(gates, 2);
        Assert.False(t2.IsCompleted);
        gates[1].SetResult(Ok(ChannelTestSupport.Account("New", ChannelAccountState.Active)));

        await t2.WaitAsync(TimeSpan.FromSeconds(10));
        _ = await client.Received(3).ListChannelAccountsAsync(Arg.Any<CancellationToken>());
        Assert.Equal(["New"], screen.Rows.Select(r => r.DisplayName));
    }

    [Fact]
    public async Task LoadAsync_CancelledWaiter_DoesNotCancelTheRunningLoad()
    {
        FakeTimeProvider time = new();
        (IChannelAccountSocketClient client, List<TaskCompletionSource<ListChannelAccountsOutcome>> gates) =
            TokenAwareGatedClient(ChannelTestSupport.Account("X", ChannelAccountState.Active));
        using ChannelAccountsScreen screen = NewScreen(client, time);
        await screen.SyncAsync();
        using CancellationTokenSource cts = new();
        Task t1 = screen.LoadAsync(cts.Token);

        await cts.CancelAsync();
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => t1);
        await CompleteAsync(screen, gates[0], Ok(ChannelTestSupport.Account("Fresh", ChannelAccountState.Active)));

        Assert.Equal(["Fresh"], screen.Rows.Select(r => r.DisplayName));
        Assert.False(screen.IsLoading);
    }

    [Fact]
    public async Task LoadAsync_WaiterCancelsItsOwnWait_OtherWaiterStillCompletesAfterOneFollowUp()
    {
        FakeTimeProvider time = new();
        (IChannelAccountSocketClient client, List<TaskCompletionSource<ListChannelAccountsOutcome>> gates) =
            TokenAwareGatedClient(ChannelTestSupport.Account("X", ChannelAccountState.Active));
        using ChannelAccountsScreen screen = NewScreen(client, time);
        await screen.SyncAsync();
        using CancellationTokenSource cts = new();
        Task running = screen.LoadAsync();
        Task a = screen.LoadAsync(cts.Token);
        Task b = screen.LoadAsync();

        await cts.CancelAsync();
        gates[0].SetResult(Ok());
        await WaitForGates(gates, 2);
        gates[1].SetResult(Ok());

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => a);
        await Task.WhenAll(running, b).WaitAsync(TimeSpan.FromSeconds(10));
        _ = await client.Received(3).ListChannelAccountsAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task LoadAsync_TokenAlreadyCancelled_ThrowsWithoutSendingARequest()
    {
        FakeTimeProvider time = new();
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts(ChannelTestSupport.Account("X", ChannelAccountState.Active));
        using ChannelAccountsScreen screen = NewScreen(client, time);
        await screen.SyncAsync();
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await screen.LoadAsync(cts.Token).ConfigureAwait(true));

        _ = await client.Received(1).ListChannelAccountsAsync(Arg.Any<CancellationToken>());
    }

    // Completes a gated request and waits for the screen to publish the result (the load raises Changed last).
    private static async Task CompleteAsync(ChannelAccountsScreen screen, TaskCompletionSource<ListChannelAccountsOutcome> gate, ListChannelAccountsOutcome outcome)
    {
        TaskCompletionSource<bool> published = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged() => published.TrySetResult(true);
        screen.Changed += OnChanged;
        try
        {
            gate.SetResult(outcome);
            _ = await published.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        }
        finally
        {
            screen.Changed -= OnChanged;
        }
    }

    [Fact]
    public void CanReconnect_FacebookDegraded_IsFalse()
        => Assert.False(ChannelAccountsScreen.CanReconnect(ChannelTestSupport.Account("F", ChannelAccountState.Degraded, kind: ChannelKind.FacebookPage)));

    [Fact]
    public void CanUpdateToken_OnlyFacebook()
    {
        Assert.True(ChannelAccountsScreen.CanUpdateToken(ChannelTestSupport.Account("F", ChannelAccountState.Disabled, kind: ChannelKind.FacebookPage)));
        Assert.False(ChannelAccountsScreen.CanUpdateToken(ChannelTestSupport.Account("Z", ChannelAccountState.Active)));
    }

    [Theory]
    [InlineData("auth_expired")]
    [InlineData("page_token_missing")]
    [InlineData("page_token_unreadable")]
    public void ReasonKey_AuthExpiredAndPageTokenReasons_AreKnown(string reason)
        => Assert.Equal("Channels_Reason_" + reason, ChannelAccountsScreen.ReasonKey(reason));

    [Fact]
    public async Task Disconnect_FacebookRow_CallsDisconnectChannelAccountOnly()
    {
        ChannelAccountSnapshot row = ChannelTestSupport.Account("F", ChannelAccountState.Active, kind: ChannelKind.FacebookPage);
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts(row);
        using ChannelAccountsScreen screen = NewScreen(client, new FakeTimeProvider());
        await screen.SyncAsync();

        _ = await screen.DisconnectAsync(row);

        _ = await client.Received(1).DisconnectChannelAccountAsync(row.ChannelAccountId, Arg.Any<CancellationToken>());
        _ = await client.DidNotReceive().ReconnectChannelAccountAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        _ = await client.DidNotReceive().ConnectAccessTokenAccountAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Sync_NewClient_NotifiesTokenFlowOfReplacedConnection()
    {
        IChannelAccountSocketClient first = ChannelTestSupport.ClientWithAccounts();
        IChannelAccountSocketClient second = ChannelTestSupport.ClientWithAccounts();
        TaskCompletionSource<OpStatus> gate = new();
        _ = first.ConnectAccessTokenAccountAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(gate.Task);
        IChannelAccountSocketClient current = first;
        using ChannelAccountsScreen screen = new(() => current, node => node == AdminPermissions.ChannelAccountManage, new FakeTimeProvider());
        await screen.SyncAsync();
        screen.TokenConnect.OpenNew(ChannelKind.FacebookPage);
        Task<bool> pending = screen.TokenConnect.SubmitAsync("1", "A", "tok");

        current = second;
        await screen.SyncAsync();

        Assert.Equal(ConnectPhase.Editing, screen.TokenConnect.Phase);
        Assert.Equal("Error_Network", screen.TokenConnect.ErrorKey);
        gate.SetResult(OpStatus.Ok);
        _ = await pending.ConfigureAwait(true);
    }

    [Fact]
    public async Task QrLogin_CountdownTick_DoesNotRaiseChanged_ButAPhaseChangeDoes()
    {
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts();
        Guid loginId = Guid.CreateVersion7();
        Action<QrLoginSnapshot>? emit = null;
        _ = client.SubscribeQrLoginUpdated(Arg.Do<Action<QrLoginSnapshot>>(cb => emit = cb)).Returns(Substitute.For<IDisposable>());
        _ = client.StartQrLoginAsync(Arg.Any<ChannelKind>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new StartQrLoginOutcome(OpStatus.Ok, loginId)));
        FakeTimeProvider time = new(new DateTimeOffset(2026, 3, 10, 8, 0, 0, TimeSpan.Zero));
        using ChannelAccountsScreen screen = NewScreen(client, time);
        await screen.SyncAsync();
        screen.QrLogin.Open(ChannelKind.ZaloPersonal, Guid.Empty, string.Empty);
        screen.QrLogin.Acknowledged = true;
        await screen.QrLogin.StartAsync();
        emit!(new QrLoginSnapshot(loginId, QrLoginStatus.Pending, "iVBORw0KGgo=", time.GetUtcNow().AddSeconds(120).ToUnixTimeMilliseconds(), Guid.Empty, string.Empty));
        int raised = 0;
        screen.Changed += () => raised++;

        time.Advance(TimeSpan.FromSeconds(1));

        Assert.Equal(119, screen.QrLogin.SecondsLeft);
        Assert.Equal(0, raised);

        emit(new QrLoginSnapshot(loginId, QrLoginStatus.Scanned, string.Empty, 0, Guid.Empty, string.Empty));

        Assert.Equal(1, raised);
    }
}
