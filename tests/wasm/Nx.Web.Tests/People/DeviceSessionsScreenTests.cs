// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nx.Contracts.Common;
using Nx.Socket.Identity.Abstractions;
using Nx.Socket.Identity.Sessions;
using Nx.Web.ViewModels.Screens;
using NSubstitute;
using Nx.Web.ViewModels.Screens.People;
using Xunit;

namespace Nx.Web.Tests.People;

public sealed class DeviceSessionsScreenTests
{
    private static readonly Guid s_member = Guid.CreateVersion7();

    private static IDeviceSessionSocketClient NewClient(DeviceSessionSnapshot[] rows)
    {
        IDeviceSessionSocketClient client = Substitute.For<IDeviceSessionSocketClient>();
        IReadOnlyList<DeviceSessionSnapshot> list = rows;
        _ = client.ListMemberDeviceSessionsAsync(s_member, Arg.Any<CancellationToken>()).Returns(Task.FromResult((OpStatus.Ok, list)));
        _ = client.RevokeDeviceSessionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        return client;
    }

    [Fact]
    public async Task Revoke_Ok_RemovesRow()
    {
        DeviceSessionSnapshot phone = new(Guid.CreateVersion7(), "Phone", 1, 2, false);
        DeviceSessionSnapshot laptop = new(Guid.CreateVersion7(), "Laptop", 1, 2, false);
        IDeviceSessionSocketClient client = NewClient([phone, laptop]);
        int signedOut = 0;
        DeviceSessionsScreen screen = new(() => client, s_member, () => { signedOut++; return Task.CompletedTask; });
        await screen.LoadAsync();

        bool ok = await screen.RevokeAsync(phone);

        Assert.True(ok);
        Assert.Equal(laptop, Assert.Single(screen.Rows));
        Assert.Equal(0, signedOut);
        _ = await client.Received(1).RevokeDeviceSessionAsync(s_member, phone.DeviceSessionId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Revoke_IsAskedFirst_AndCancelSendsNothing()
    {
        DeviceSessionSnapshot phone = new(Guid.CreateVersion7(), "Phone", 1, 2, false);
        IDeviceSessionSocketClient client = NewClient([phone]);
        DeviceSessionsScreen screen = new(() => client, s_member, static () => Task.CompletedTask);
        await screen.LoadAsync();

        Assert.False(await screen.ConfirmRevokeAsync());
        screen.RequestRevoke(phone);
        Assert.Equal(phone, screen.PendingRevoke);
        screen.CancelRevoke();
        Assert.False(await screen.ConfirmRevokeAsync());

        _ = await client.DidNotReceive().RevokeDeviceSessionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        screen.RequestRevoke(phone);
        Assert.True(await screen.ConfirmRevokeAsync());
        Assert.Null(screen.PendingRevoke);
        Assert.Empty(screen.Rows);
    }

    [Fact]
    public async Task Revoke_Refused_KeepsTheQuestionOpen_WithTheReasonInIt_NotOverTheTable()
    {
        DeviceSessionSnapshot phone = new(Guid.CreateVersion7(), "Phone", 1, 2, false);
        IDeviceSessionSocketClient client = NewClient([phone]);
        _ = client.RevokeDeviceSessionAsync(s_member, phone.DeviceSessionId, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Forbidden));
        DeviceSessionsScreen screen = new(() => client, s_member, static () => Task.CompletedTask);
        await screen.LoadAsync();
        screen.RequestRevoke(phone);

        Assert.False(await screen.ConfirmRevokeAsync());

        Assert.Equal(phone, screen.PendingRevoke);
        Assert.Equal("Error_Forbidden", screen.RevokeErrorKey);
        Assert.Null(screen.ErrorKey);
        screen.CancelRevoke();
        screen.RequestRevoke(phone);
        Assert.Null(screen.RevokeErrorKey);
    }

    [Fact]
    public async Task Revoke_RefusedAfterCancel_IsSaidOverTheTable()
    {
        DeviceSessionSnapshot phone = new(Guid.CreateVersion7(), "Phone", 1, 2, false);
        IDeviceSessionSocketClient client = NewClient([phone]);
        TaskCompletionSource<OpStatus> answer = new();
        _ = client.RevokeDeviceSessionAsync(s_member, phone.DeviceSessionId, Arg.Any<CancellationToken>()).Returns(answer.Task);
        DeviceSessionsScreen screen = new(() => client, s_member, static () => Task.CompletedTask);
        await screen.LoadAsync();
        screen.RequestRevoke(phone);
        Task<bool> confirmed = screen.ConfirmRevokeAsync();

        screen.CancelRevoke();
        answer.SetResult(OpStatus.Forbidden);

        Assert.False(await confirmed.ConfigureAwait(true));
        Assert.Null(screen.PendingRevoke);
        Assert.Equal("Error_Forbidden", screen.ErrorKey);
    }

    [Fact]
    public async Task RevokeCurrent_SignsOut()
    {
        DeviceSessionSnapshot current = new(Guid.CreateVersion7(), "This browser", 1, 2, true);
        IDeviceSessionSocketClient client = NewClient([current]);
        int signedOut = 0;
        DeviceSessionsScreen screen = new(() => client, s_member, () => { signedOut++; return Task.CompletedTask; });
        await screen.LoadAsync();

        bool ok = await screen.RevokeAsync(current);

        Assert.True(ok);
        Assert.Equal(1, signedOut);
    }

    [Fact]
    public async Task Revoke_ConnectionDroppedWhileAwaiting_ShowsNetworkErrorAndKeepsRow()
    {
        DeviceSessionSnapshot phone = new(Guid.CreateVersion7(), "Phone", 1, 2, false);
        IDeviceSessionSocketClient client = NewClient([phone]);
        _ = client.RevokeDeviceSessionAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<OpStatus>(new OperationCanceledException()));
        DeviceSessionsScreen screen = new(() => client, s_member, static () => Task.CompletedTask);
        await screen.LoadAsync();

        bool ok = await screen.RevokeAsync(phone);

        Assert.False(ok);
        Assert.Equal(ScreenErrors.Network, screen.ErrorKey);
        Assert.False(screen.IsBusy);
        Assert.Equal(phone, Assert.Single(screen.Rows));
    }

    private static (IDeviceSessionSocketClient Client, TaskCompletionSource<(OpStatus, IReadOnlyList<DeviceSessionSnapshot>)> First, TaskCompletionSource<(OpStatus, IReadOnlyList<DeviceSessionSnapshot>)>? Second) NewOverlapping(bool secondPending, DeviceSessionSnapshot laptop)
    {
        IDeviceSessionSocketClient client = Substitute.For<IDeviceSessionSocketClient>();
        TaskCompletionSource<(OpStatus, IReadOnlyList<DeviceSessionSnapshot>)> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<(OpStatus, IReadOnlyList<DeviceSessionSnapshot>)>? second = secondPending
            ? new(TaskCreationOptions.RunContinuationsAsynchronously)
            : null;
        IReadOnlyList<DeviceSessionSnapshot> laptopList = [laptop];
        Task<(OpStatus, IReadOnlyList<DeviceSessionSnapshot>)> secondTask = second?.Task ?? Task.FromResult((OpStatus.Ok, laptopList));
        _ = client.ListMemberDeviceSessionsAsync(s_member, Arg.Any<CancellationToken>()).Returns(first.Task, secondTask);
        return (client, first, second);
    }

    [Fact]
    public async Task Load_Overlapping_NewestResponseWins()
    {
        DeviceSessionSnapshot phone = new(Guid.CreateVersion7(), "Phone", 1, 2, false);
        DeviceSessionSnapshot laptop = new(Guid.CreateVersion7(), "Laptop", 1, 2, false);
        (IDeviceSessionSocketClient client, TaskCompletionSource<(OpStatus, IReadOnlyList<DeviceSessionSnapshot>)> first, _) = NewOverlapping(false, laptop);
        DeviceSessionsScreen screen = new(() => client, s_member, () => Task.CompletedTask);

        Task load1 = screen.LoadAsync();
        await screen.LoadAsync().ConfigureAwait(true);

        Assert.Equal(laptop, Assert.Single(screen.Rows));
        Assert.False(screen.IsLoading);

        IReadOnlyList<DeviceSessionSnapshot> phoneList = [phone];
        first.SetResult((OpStatus.Ok, phoneList));
        await load1.ConfigureAwait(true);

        Assert.Equal(laptop, Assert.Single(screen.Rows));
        Assert.False(screen.IsLoading);
    }

    [Fact]
    public async Task Load_SupersededLoad_DoesNotClearLoadingOfNewest()
    {
        DeviceSessionSnapshot phone = new(Guid.CreateVersion7(), "Phone", 1, 2, false);
        DeviceSessionSnapshot laptop = new(Guid.CreateVersion7(), "Laptop", 1, 2, false);
        (IDeviceSessionSocketClient client, TaskCompletionSource<(OpStatus, IReadOnlyList<DeviceSessionSnapshot>)> first, TaskCompletionSource<(OpStatus, IReadOnlyList<DeviceSessionSnapshot>)>? second) = NewOverlapping(true, laptop);
        DeviceSessionsScreen screen = new(() => client, s_member, () => Task.CompletedTask);

        Task load1 = screen.LoadAsync();
        Task load2 = screen.LoadAsync();
        IReadOnlyList<DeviceSessionSnapshot> phoneList = [phone];
        first.SetResult((OpStatus.Ok, phoneList));
        await load1.ConfigureAwait(true);

        Assert.True(screen.IsLoading);
        Assert.Empty(screen.Rows);

        IReadOnlyList<DeviceSessionSnapshot> laptopList = [laptop];
        second!.SetResult((OpStatus.Ok, laptopList));
        await load2.ConfigureAwait(true);

        Assert.False(screen.IsLoading);
        Assert.Equal(laptop, Assert.Single(screen.Rows));
    }
}
