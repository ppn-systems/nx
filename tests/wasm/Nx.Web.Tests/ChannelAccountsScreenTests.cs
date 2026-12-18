// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

public sealed class ChannelAccountsScreenTests
{
    private static ChannelAccountsScreen NewScreen(IOmnichannelSocketClient? client, FakeTimeProvider time, bool can = true)
        => new(() => client, node => can && node == AdminPermissions.ChannelAccountManage, time);

    [Fact]
    public async Task Load_Ok_SortsNeedsReloginFirst()
    {
        IOmnichannelSocketClient client = OmniTestSupport.ClientWithAccounts(
            OmniTestSupport.Account("Beta", ChannelAccountState.Active),
            OmniTestSupport.Account("alpha", ChannelAccountState.Active),
            OmniTestSupport.Account("Zed", ChannelAccountState.NeedsRelogin));
        using ChannelAccountsScreen screen = NewScreen(client, new FakeTimeProvider());

        await screen.SyncAsync();

        Assert.Equal(["Zed", "alpha", "Beta"], screen.Rows.Select(r => r.DisplayName));
        Assert.Equal(1, screen.NeedsReloginCount);
        Assert.False(screen.IsLoading);
    }

    [Fact]
    public async Task Load_Forbidden_SetsForbiddenErrorAndKeepsRows()
    {
        IOmnichannelSocketClient client = OmniTestSupport.ClientWithAccounts(OmniTestSupport.Account("A", ChannelAccountState.Active));
        using ChannelAccountsScreen screen = NewScreen(client, new FakeTimeProvider());
        await screen.SyncAsync();
        _ = client.ListOmniChannelAccountsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ListOmniChannelAccountsOutcome(OpStatus.Forbidden, [])));

        await screen.LoadAsync();

        Assert.Equal("Error_Forbidden", screen.ErrorKey);
        Assert.True(screen.IsForbidden);
        _ = Assert.Single(screen.Rows);
    }

    [Fact]
    public async Task StatusEvent_UpdatesRowAndNeedsReloginCount()
    {
        OmniChannelAccountSnapshot a = OmniTestSupport.Account("A", ChannelAccountState.Active);
        IOmnichannelSocketClient client = OmniTestSupport.ClientWithAccounts(a);
        Action<OmniChannelAccountSnapshot>? callback = null;
        _ = client.SubscribeOmniChannelAccountStatusChanged(Arg.Do<Action<OmniChannelAccountSnapshot>>(cb => callback = cb))
            .Returns(Substitute.For<IDisposable>());
        using ChannelAccountsScreen screen = NewScreen(client, new FakeTimeProvider());
        await screen.SyncAsync();
        int raised = 0;
        screen.Changed += () => raised++;

        callback!(a with { State = ChannelAccountState.NeedsRelogin, StateReason = "session_expired" });
        OmniChannelAccountSnapshot added = OmniTestSupport.Account("B", ChannelAccountState.Active);
        callback(added);

        Assert.Equal(2, screen.Rows.Count);
        Assert.Equal(ChannelAccountState.NeedsRelogin, screen.Rows[0].State);
        Assert.Equal(1, screen.NeedsReloginCount);
        Assert.True(raised >= 2);

        callback(a with { State = ChannelAccountState.Active });
        Assert.Equal(0, screen.NeedsReloginCount);
    }

    [Fact]
    public async Task Poll_After60Seconds_ReloadsList()
    {
        FakeTimeProvider time = new();
        IOmnichannelSocketClient client = OmniTestSupport.ClientWithAccounts(OmniTestSupport.Account("A", ChannelAccountState.Active));
        using ChannelAccountsScreen screen = NewScreen(client, time);
        await screen.SyncAsync();
        _ = await client.Received(1).ListOmniChannelAccountsAsync(Arg.Any<CancellationToken>());

        time.Advance(TimeSpan.FromSeconds(59));
        _ = await client.Received(1).ListOmniChannelAccountsAsync(Arg.Any<CancellationToken>());
        time.Advance(TimeSpan.FromSeconds(1));

        _ = await client.Received(2).ListOmniChannelAccountsAsync(Arg.Any<CancellationToken>());
        Assert.False(screen.IsLoading);
    }

    [Fact]
    public async Task Sync_WithoutPermission_ClearsRowsAndSubscribesNothing()
    {
        IOmnichannelSocketClient client = OmniTestSupport.ClientWithAccounts(OmniTestSupport.Account("A", ChannelAccountState.NeedsRelogin));
        bool can = true;
        using ChannelAccountsScreen screen = new(() => client, _ => can, new FakeTimeProvider());
        await screen.SyncAsync();
        Assert.Equal(1, screen.NeedsReloginCount);

        can = false;
        await screen.SyncAsync();

        Assert.Empty(screen.Rows);
        Assert.Equal(0, screen.NeedsReloginCount);

        IOmnichannelSocketClient other = OmniTestSupport.ClientWithAccounts();
        using ChannelAccountsScreen denied = NewScreen(other, new FakeTimeProvider(), can: false);
        await denied.SyncAsync();
        _ = other.DidNotReceive().SubscribeOmniChannelAccountStatusChanged(Arg.Any<Action<OmniChannelAccountSnapshot>>());
        _ = await other.DidNotReceive().ListOmniChannelAccountsAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Sync_NewClient_ResubscribesAndReloads()
    {
        IOmnichannelSocketClient first = OmniTestSupport.ClientWithAccounts(OmniTestSupport.Account("A", ChannelAccountState.Active));
        IOmnichannelSocketClient second = OmniTestSupport.ClientWithAccounts(OmniTestSupport.Account("B", ChannelAccountState.Active));
        IOmnichannelSocketClient current = first;
        IDisposable firstSub = Substitute.For<IDisposable>();
        _ = first.SubscribeOmniChannelAccountStatusChanged(Arg.Any<Action<OmniChannelAccountSnapshot>>()).Returns(firstSub);
        using ChannelAccountsScreen screen = new(() => current, _ => true, new FakeTimeProvider());
        await screen.SyncAsync();
        await screen.SyncAsync();
        _ = await first.Received(1).ListOmniChannelAccountsAsync(Arg.Any<CancellationToken>());

        current = second;
        await screen.SyncAsync();

        firstSub.Received(1).Dispose();
        _ = second.Received(1).SubscribeOmniChannelAccountStatusChanged(Arg.Any<Action<OmniChannelAccountSnapshot>>());
        Assert.Equal("B", Assert.Single(screen.Rows).DisplayName);
    }

    [Fact]
    public async Task Disconnect_Ok_ReloadsAndDoesNotChangeStateLocally()
    {
        OmniChannelAccountSnapshot a = OmniTestSupport.Account("A", ChannelAccountState.Active);
        IOmnichannelSocketClient client = OmniTestSupport.ClientWithAccounts(a);
        using ChannelAccountsScreen screen = NewScreen(client, new FakeTimeProvider());
        await screen.SyncAsync();

        bool ok = await screen.DisconnectAsync(a);

        Assert.True(ok);
        _ = await client.Received(1).DisconnectOmniChannelAccountAsync(a.ChannelAccountId, Arg.Any<CancellationToken>());
        _ = await client.Received(2).ListOmniChannelAccountsAsync(Arg.Any<CancellationToken>());
        Assert.Equal(ChannelAccountState.Active, Assert.Single(screen.Rows).State);

        _ = client.DisconnectOmniChannelAccountAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Forbidden));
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
        => Assert.Equal(expected, ChannelAccountsScreen.CanReconnect(OmniTestSupport.Account("A", state)));

    [Fact]
    public void CanRelogin_FollowsCapabilityFlag()
    {
        OmniChannelAccountSnapshot needs = OmniTestSupport.Account("A", ChannelAccountState.NeedsRelogin);
        OmniChannelAccountSnapshot active = OmniTestSupport.Account("A", ChannelAccountState.Active);
        OmniChannelAccountSnapshot facebook = OmniTestSupport.Account("P", ChannelAccountState.NeedsRelogin, kind: ChannelKind.FacebookPage);

        Assert.Equal(OmniChannelCapabilities.ZaloRelogin, ChannelAccountsScreen.CanRelogin(needs));
        Assert.Equal(!OmniChannelCapabilities.ZaloRelogin, ChannelAccountsScreen.NeedsUnavailableRelogin(needs));
        Assert.False(ChannelAccountsScreen.CanRelogin(active));
        Assert.False(ChannelAccountsScreen.CanRelogin(facebook));
        Assert.False(ChannelAccountsScreen.CanDisconnect(OmniTestSupport.Account("A", ChannelAccountState.Disabled)));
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
}
