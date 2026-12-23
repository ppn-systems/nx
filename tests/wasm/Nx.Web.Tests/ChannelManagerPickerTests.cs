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
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Socket.Abstractions;
using Nx.Socket.Identity;
using Nx.Socket.Omnichannel;
using Nx.Web.ViewModels.Screens;
using Nx.Web.ViewModels.Session;
using Xunit;

namespace Nx.Web.Tests;

public sealed class ChannelManagerPickerTests
{
    private static readonly Guid s_an = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid s_binh = Guid.Parse("00000000-0000-0000-0000-0000000000b2");

    private static IMemberSocketClient Identity(OpStatus status = OpStatus.Ok)
    {
        IMemberSocketClient identity = Substitute.For<IMemberSocketClient>();
        IReadOnlyList<OrganizationMemberSnapshot> members =
        [
            new(s_binh, "Trần Bình", "binh@example.test"),
            new(s_an, "Nguyễn Văn An", "an.nv@example.test"),
        ];
        FakeDirectory.Serve(identity, members, status);
        return identity;
    }

    private static IChannelAccountSocketClient Omni(OpStatus status = OpStatus.Ok)
    {
        IChannelAccountSocketClient omni = Substitute.For<IChannelAccountSocketClient>();
        _ = omni.SetChannelAccountManagerAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(status));
        return omni;
    }

    private static ChannelAccountSnapshot Account(Guid manager = default)
        => ChannelTestSupport.Account("Zalo Sales", ChannelAccountState.Active, manager: manager);

    private sealed class Counter
    {
        public int Reloads;

        public Task Reload()
        {
            this.Reloads++;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task SetQuery_ThenClear_RestoresAllMembersInNameOrder()
    {
        Counter counter = new();
        using ChannelManagerPicker picker = new(() => Omni(), () => Identity(), counter.Reload);
        await picker.OpenAsync(Account());

        await picker.Search.SetAndWaitAsync("binh");
        Assert.Equal([s_binh], [.. picker.Search.Results.Select(m => m.MemberId)]);
        await picker.Search.SetAndWaitAsync(string.Empty);

        Assert.Equal([s_an, s_binh], [.. picker.Search.Results.Select(static m => m.MemberId)]);
    }

    [Fact]
    public async Task OpenAsync_SearchThatFails_ShowsNoRowsAndTheFailure()
    {
        Counter counter = new();
        using ChannelManagerPicker picker = new(() => Omni(), () => Identity(OpStatus.Fault), counter.Reload);

        await picker.OpenAsync(Account());

        Assert.Empty(picker.Search.Results);
        Assert.False(picker.Search.HasNoMatches);
        Assert.Equal(ScreenErrors.ForStatus(OpStatus.Fault), picker.Search.ErrorKey);
    }

    [Fact]
    public async Task OpenAsync_LoadsActiveMembersAndPreselectsCurrentManager()
    {
        Counter counter = new();
        using ChannelManagerPicker picker = new(() => Omni(), () => Identity(), counter.Reload);

        await picker.OpenAsync(Account(s_an));

        Assert.True(picker.IsOpen);
        Assert.Equal(s_an, picker.SelectedMemberId);
        Assert.Equal(["Nguyễn Văn An", "Trần Bình"], picker.Search.Results.Select(m => m.DisplayName));
        Assert.Equal("Nguyễn Văn An", picker.NameOf(s_an));
        Assert.False(picker.CanSave);
        Assert.True(picker.CanClear);
    }

    [Fact]
    public async Task SetQuery_AccentInsensitive_FindsNguyenForNguyễn()
    {
        using ChannelManagerPicker picker = new(() => Omni(), () => Identity(), new Counter().Reload);
        await picker.OpenAsync(Account());

        await picker.Search.SetAndWaitAsync("nguyen");

        Assert.Equal("Nguyễn Văn An", Assert.Single(picker.Search.Results).DisplayName);
    }

    [Fact]
    public async Task SetQuery_MatchesEmail()
    {
        using ChannelManagerPicker picker = new(() => Omni(), () => Identity(), new Counter().Reload);
        await picker.OpenAsync(Account());

        await picker.Search.SetAndWaitAsync("binh@");

        Assert.Equal(s_binh, Assert.Single(picker.Search.Results).MemberId);
    }

    [Fact]
    public async Task SaveAsync_CallsSetChannelAccountManagerWithSelectedMemberAndReloads()
    {
        IChannelAccountSocketClient omni = Omni();
        Counter counter = new();
        ChannelAccountSnapshot account = Account();
        using ChannelManagerPicker picker = new(() => omni, () => Identity(), counter.Reload);
        await picker.OpenAsync(account);
        picker.Select(s_binh);

        bool saved = await picker.SaveAsync();

        Assert.True(saved);
        Assert.False(picker.IsOpen);
        _ = await omni.Received(1).SetChannelAccountManagerAsync(account.ChannelAccountId, s_binh, Arg.Any<CancellationToken>());
        Assert.Equal(1, counter.Reloads);
    }

    [Fact]
    public async Task SaveAsync_SameAsCurrent_IsNotAllowed()
    {
        IChannelAccountSocketClient omni = Omni();
        using ChannelManagerPicker picker = new(() => omni, () => Identity(), new Counter().Reload);
        await picker.OpenAsync(Account(s_an));

        Assert.False(picker.CanSave);
        Assert.False(await picker.SaveAsync());
        _ = await omni.DidNotReceive().SetChannelAccountManagerAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ClearAsync_CallsWithEmptyGuidAndCloses()
    {
        IChannelAccountSocketClient omni = Omni();
        Counter counter = new();
        ChannelAccountSnapshot account = Account(s_an);
        using ChannelManagerPicker picker = new(() => omni, () => Identity(), counter.Reload);
        await picker.OpenAsync(account);

        Assert.True(await picker.ClearAsync());

        Assert.False(picker.IsOpen);
        _ = await omni.Received(1).SetChannelAccountManagerAsync(account.ChannelAccountId, Guid.Empty, Arg.Any<CancellationToken>());
        Assert.Equal(1, counter.Reloads);
    }

    [Fact]
    public async Task SaveAsync_Forbidden_KeepsDialogOpenAndSetsForbiddenKey()
    {
        Counter counter = new();
        using ChannelManagerPicker picker = new(() => Omni(OpStatus.Forbidden), () => Identity(), counter.Reload);
        await picker.OpenAsync(Account());
        picker.Select(s_an);

        Assert.False(await picker.SaveAsync());

        Assert.True(picker.IsOpen);
        Assert.Equal(ScreenErrors.ForStatus(OpStatus.Forbidden), picker.ErrorKey);
        Assert.Equal(0, counter.Reloads);
        Assert.False(picker.IsBusy);
    }

    [Fact]
    public async Task SaveAsync_NotFound_SetsErrorKeyAndKeepsDialogOpen()
    {
        using ChannelManagerPicker picker = new(() => Omni(OpStatus.NotFound), () => Identity(), new Counter().Reload);
        await picker.OpenAsync(Account());
        picker.Select(s_an);

        Assert.False(await picker.SaveAsync());

        Assert.True(picker.IsOpen);
        Assert.Equal(ScreenErrors.ForStatus(OpStatus.NotFound), picker.ErrorKey);
    }

    [Fact]
    public async Task SaveAsync_TransportFailure_SetsNetworkKey()
    {
        IChannelAccountSocketClient omni = Substitute.For<IChannelAccountSocketClient>();
        _ = omni.SetChannelAccountManagerAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns<Task<OpStatus>>(_ => throw new InvalidOperationException("down"));
        using ChannelManagerPicker picker = new(() => omni, () => Identity(), new Counter().Reload);
        await picker.OpenAsync(Account());
        picker.Select(s_an);

        Assert.False(await picker.SaveAsync());

        Assert.True(picker.IsOpen);
        Assert.Equal(ScreenErrors.Network, picker.ErrorKey);
        Assert.False(picker.IsBusy);
    }

    [Fact]
    public async Task SaveAsync_WhileBusy_SendsOnlyOnce()
    {
        TaskCompletionSource<OpStatus> gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        IChannelAccountSocketClient omni = Substitute.For<IChannelAccountSocketClient>();
        _ = omni.SetChannelAccountManagerAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(gate.Task);
        using ChannelManagerPicker picker = new(() => omni, () => Identity(), new Counter().Reload);
        await picker.OpenAsync(Account());
        picker.Select(s_an);

        Task<bool> first = picker.SaveAsync();
        Task<bool> second = picker.SaveAsync();
        gate.SetResult(OpStatus.Ok);

        Assert.False(await second.ConfigureAwait(true));
        Assert.True(await first.ConfigureAwait(true));
        _ = await omni.Received(1).SetChannelAccountManagerAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SearchThatFails_IsAskedAgainByRetry()
    {
        IMemberSocketClient identity = Identity(OpStatus.Unavailable);
        using ChannelManagerPicker picker = new(() => Omni(), () => identity, new Counter().Reload);
        await picker.OpenAsync(Account());
        Assert.Equal(ScreenErrors.ForStatus(OpStatus.Unavailable), picker.Search.ErrorKey);

        FakeDirectory.Serve(identity, [new(s_an, "Nguyễn Văn An", "an.nv@example.test"), new(s_binh, "Trần Bình", "binh@example.test")]);
        await picker.Search.RetryAsync();
        picker.Select(s_an);

        Assert.Null(picker.Search.ErrorKey);
        Assert.Equal(2, picker.Search.Results.Count);
        Assert.True(picker.CanSave);
    }

    [Fact]
    public async Task NameOf_UnknownManager_ReturnsNull()
    {
        using ChannelManagerPicker picker = new(() => Omni(), () => Identity(), new Counter().Reload);
        await picker.EnsureMembersAsync();

        Assert.Null(picker.NameOf(Guid.CreateVersion7()));
        Assert.Null(picker.NameOf(Guid.Empty));
        Assert.Equal("Trần Bình", picker.NameOf(s_binh));
    }

    [Fact]
    public async Task HasLoadedMembers_DistinguishesLoadingFailedAndLoadedButMissing()
    {
        using ChannelManagerPicker loading = new(() => Omni(), () => Identity(), new Counter().Reload);
        Assert.False(loading.HasLoadedMembers);
        Assert.Null(loading.NameOf(s_an));

        using ChannelManagerPicker failed = new(() => Omni(), () => Identity(OpStatus.Unavailable), new Counter().Reload);
        await failed.EnsureMembersAsync();
        Assert.False(failed.HasLoadedMembers);
        Assert.False(failed.IsGone(s_an));

        using ChannelManagerPicker loaded = new(() => Omni(), () => Identity(), new Counter().Reload);
        await loaded.EnsureMembersAsync();
        Assert.True(loaded.HasLoadedMembers);
        Assert.Null(loaded.NameOf(Guid.CreateVersion7()));
        Assert.Equal("Nguyễn Văn An", loaded.NameOf(s_an));
    }

    [Fact]
    public async Task OpenAsync_Twice_ResetsQueryAndError()
    {
        using ChannelManagerPicker picker = new(() => Omni(OpStatus.Forbidden), () => Identity(), new Counter().Reload);
        await picker.OpenAsync(Account());
        await picker.Search.SetAndWaitAsync("tran");
        picker.Select(s_an);
        _ = await picker.SaveAsync();
        Assert.NotNull(picker.ErrorKey);

        await picker.OpenAsync(Account(s_binh));

        Assert.Equal(string.Empty, picker.Search.Query);
        Assert.Null(picker.ErrorKey);
        Assert.Equal(s_binh, picker.SelectedMemberId);
        Assert.Equal(2, picker.Search.Results.Count);
    }

    [Fact]
    public void Initials_UsesFirstAndLastWord()
    {
        Assert.Equal("NA", ChannelManagerPicker.Initials("Nguyễn Văn An"));
        Assert.Equal("A", ChannelManagerPicker.Initials("An"));
        Assert.Equal("?", ChannelManagerPicker.Initials("  "));
        Assert.Equal("?", ChannelManagerPicker.Initials(null));
    }

    [Fact]
    public async Task ChannelAccountsScreen_StatusEvent_KeepsManagerMemberIdOnTheRow()
    {
        ChannelAccountSnapshot a = ChannelTestSupport.Account("A", ChannelAccountState.Active);
        IChannelAccountSocketClient client = ChannelTestSupport.ClientWithAccounts(a);
        Action<ChannelAccountSnapshot>? callback = null;
        _ = client.SubscribeChannelAccountStatusChanges(Arg.Do<Action<ChannelAccountSnapshot>>(cb => callback = cb))
            .Returns(Substitute.For<IDisposable>());
        using ChannelAccountsScreen screen = new(() => client, node => node == AdminPermissions.ChannelAccountManage, new FakeTimeProvider());
        await screen.SyncAsync();

        callback!(a with { ManagerMemberId = s_an });

        Assert.Equal(s_an, Assert.Single(screen.Rows).ManagerMemberId);
    }
}
