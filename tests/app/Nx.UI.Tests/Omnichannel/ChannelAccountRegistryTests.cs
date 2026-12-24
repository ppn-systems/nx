// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>Direct tests of <see cref="ChannelAccountRegistry"/>.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources.")]
public sealed class ChannelAccountRegistryTests
{
    private static readonly Guid s_a = Guid.Parse("01930000-0000-7000-8000-00000000e301");
    private static readonly Guid s_b = Guid.Parse("01930000-0000-7000-8000-00000000e302");

    [Fact]
    public async Task RefreshAsync_Ok_ReplacesStates_AndRaisesNoticesOnce()
    {
        Fixture f = new();
        _ = f.Socket.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(
            new ListChannelAccountsOutcome(OpStatus.Ok, [ChannelSnapshots.AccountSnap(ChannelAccountState.NeedsRelogin)], true));
        List<IReadOnlyList<ChannelAccountNoticeItem>> raised = [];
        f.Registry.ChannelAccountNoticesChanged += raised.Add;

        await f.Registry.RefreshAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal("Zalo A", Assert.Single(Assert.Single(raised)).DisplayName);
        Assert.True(f.Registry.IsSendUnavailable(ChannelSnapshots.Account));
    }

    [Fact]
    public async Task RefreshAsync_Throws_IsSwallowed_ButCancellationPropagates()
    {
        Fixture f = new();
        _ = f.Socket.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>())
            .Returns<ListChannelAccountsOutcome>(_ => throw new InvalidOperationException("down"));
        await f.Registry.RefreshAsync(CancellationToken.None).ConfigureAwait(true);

        _ = f.Socket.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>())
            .Returns<ListChannelAccountsOutcome>(_ => throw new OperationCanceledException());
        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Registry.RefreshAsync(CancellationToken.None)).ConfigureAwait(true);
    }

    [Fact]
    public void OnPush_RaisesRoomChangedPerAffectedRoomThenNoticesOnce_AndPersistsEach()
    {
        Fixture f = new();
        _ = f.Rooms.Restore(ChannelRoomStoreTests.Room(s_a));
        _ = f.Rooms.Restore(ChannelRoomStoreTests.Room(s_b) with { ChannelAccountId = Guid.NewGuid() });
        List<string> events = [];
        f.Rooms.RoomChanged += r => events.Add("Room:" + r.RoomId);
        f.Registry.ChannelAccountNoticesChanged += _ => events.Add("Notices");

        f.Registry.OnPush(ChannelSnapshots.AccountSnap(ChannelAccountState.NeedsRelogin));

        Assert.Equal(["Room:" + s_a, "Notices"], events);
        Assert.True(f.Rooms[s_a].IsExternalSendUnavailable);
        Assert.False(f.Rooms[s_b].IsExternalSendUnavailable);
    }

    [Fact]
    public async Task Notices_OnlyForManagers_OnlyNeedsRelogin_SortedByName()
    {
        Fixture f = new();
        _ = f.Socket.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(new ListChannelAccountsOutcome(
            OpStatus.Ok,
            [
                ChannelSnapshots.AccountSnap(ChannelAccountState.NeedsRelogin, s_b, name: "b"),
                ChannelSnapshots.AccountSnap(ChannelAccountState.NeedsRelogin, s_a, name: "A"),
                ChannelSnapshots.AccountSnap(ChannelAccountState.Active, Guid.NewGuid(), name: "C"),
            ],
            false));
        await f.Registry.RefreshAsync(CancellationToken.None).ConfigureAwait(true);
        Assert.Empty(await f.Registry.LoadChannelAccountNoticesAsync().ConfigureAwait(true));

        _ = f.Socket.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(new ListChannelAccountsOutcome(
            OpStatus.Ok,
            [
                ChannelSnapshots.AccountSnap(ChannelAccountState.NeedsRelogin, s_b, name: "b"),
                ChannelSnapshots.AccountSnap(ChannelAccountState.NeedsRelogin, s_a, name: "A"),
                ChannelSnapshots.AccountSnap(ChannelAccountState.Active, Guid.NewGuid(), name: "C"),
            ],
            true));
        await f.Registry.RefreshAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(["A", "b"], (await f.Registry.LoadChannelAccountNoticesAsync().ConfigureAwait(true)).Select(n => n.DisplayName));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Notices_TokenLinkedAccountNeedingSignIn_ShowsToAManagerAndNobodyElse(bool manages)
    {
        Fixture f = new();
        _ = f.Socket.ChannelAccounts.ListChannelAccountsAsync(Arg.Any<CancellationToken>()).Returns(new ListChannelAccountsOutcome(
            OpStatus.Ok,
            [ChannelSnapshots.AccountSnap(ChannelAccountState.NeedsRelogin, name: "Page") with { Kind = ChannelKind.FacebookPage }],
            manages));
        await f.Registry.RefreshAsync(CancellationToken.None).ConfigureAwait(true);

        IReadOnlyList<ChannelAccountNoticeItem> notices = await f.Registry.LoadChannelAccountNoticesAsync().ConfigureAwait(true);

        Assert.Equal(manages ? ["Page"] : [], notices.Select(static n => n.DisplayName));
    }

    [Fact]
    public void IsChannelAccountManager_UsesTheLiveAccount_EmptyIdsAreFalse()
    {
        Fixture f = new();
        f.Registry.OnPush(ChannelSnapshots.AccountSnap(ChannelAccountState.Active, manager: SessionHarness.Other));

        Assert.False(f.Registry.IsChannelAccountManager(Guid.Empty));
        Assert.False(f.Registry.IsChannelAccountManager(ChannelSnapshots.Account));

        f.State.Account = f.State.Account with { MemberId = SessionHarness.Other };

        Assert.True(f.Registry.IsChannelAccountManager(ChannelSnapshots.Account));

        f.State.Account = f.State.Account with { MemberId = Guid.Empty };

        Assert.False(f.Registry.IsChannelAccountManager(ChannelSnapshots.Account));
    }

    [Fact]
    public void IsSendUnavailable_UnknownOrEmptyAccountCountsAsAvailable()
    {
        Fixture f = new();

        Assert.False(f.Registry.IsSendUnavailable(Guid.Empty));
        Assert.False(f.Registry.IsSendUnavailable(s_a));
    }

    private sealed class Fixture
    {
        public Fixture()
        {
            this.Socket = Substitute.For<ISocketSession>();
            this.State = new FakeWorkspaceSessionState();
            this.Rooms = new ChannelRoomStore(new LoggedWorkspaceStore());
            this.Registry = new ChannelAccountRegistry(this.Socket.ChannelAccounts, this.State, this.Rooms);
        }

        public ISocketSession Socket { get; }

        public FakeWorkspaceSessionState State { get; }

        public ChannelRoomStore Rooms { get; }

        public ChannelAccountRegistry Registry { get; }
    }
}
