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
using Nx.UI.Core.Localization;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Settings;
using Xunit;

namespace Nx.UI.Tests.Settings;

public sealed class DeviceSessionsViewModelTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 24, 9, 30, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(s_now);
    private readonly IDeviceSessionWorkspaceSession _session = Substitute.For<IDeviceSessionWorkspaceSession>();
    private readonly LocalizationService _loc = new();

    private readonly DeviceSessionItem _current = Item("Máy đang dùng", daysSeen: -9, current: true);
    private readonly DeviceSessionItem _old = Item(string.Empty, daysSeen: -5);
    private readonly DeviceSessionItem _recent = Item("Điện thoại", daysSeen: -1);

    public DeviceSessionsViewModelTests()
    {
        this.Lists(_old, _current, _recent);
        _ = _session.RevokeOwnDeviceSessionAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
    }

    [Fact]
    public async Task Load_PutsTheCurrentDeviceFirst_ThenTheLastActive_WithDaysAndANeutralName()
    {
        using DeviceSessionsViewModel devices = await this.LoadedAsync().ConfigureAwait(true);

        Assert.Equal([_current.DeviceSessionId, _recent.DeviceSessionId, _old.DeviceSessionId], Ids(devices));
        Assert.Equal([false, true, true], devices.Rows.Select(static r => r.ShowsSignOut));
        Assert.Equal(_loc.SettingsDeviceUnnamed, devices.Rows[2].Name);
        Assert.Equal("Đăng nhập ngày 14/12/2026", devices.Rows[1].SignedInText);
        Assert.Equal("Hoạt động gần nhất ngày 23/12/2026", devices.Rows[1].LastActiveText);
        Assert.False(devices.IsLoading);
        Assert.False(devices.HasLoadError);
    }

    [Fact]
    public async Task ALanguageChange_RewritesTheRows()
    {
        using DeviceSessionsViewModel devices = await this.LoadedAsync().ConfigureAwait(true);
        List<string?> changed = [];
        devices.Rows[1].PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        _loc.Locale = AppLocale.English;

        Assert.Equal([string.Empty], changed);
        Assert.Equal("Signed in on 14/12/2026", devices.Rows[1].SignedInText);
    }

    [Fact]
    public async Task NothingIsRevokedBeforeTheMemberConfirms()
    {
        using DeviceSessionsViewModel devices = await this.LoadedAsync().ConfigureAwait(true);
        DeviceSessionRowViewModel row = devices.Rows[1];

        await row.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
        Assert.True(devices.SignOutOthersCommand.ExecuteAsync(null).IsCompletedSuccessfully);
        row.AskCommand.Execute(null);
        row.CancelCommand.Execute(null);
        await row.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
        devices.AskOthersCommand.Execute(null);
        devices.CancelOthersCommand.Execute(null);
        Task unasked = devices.SignOutOthersCommand.ExecuteAsync(null);

        // Finished at once: a run that had started would be waiting for its pause.
        Assert.True(unasked.IsCompletedSuccessfully);

        this.AssertRevoked();
    }

    [Fact]
    public async Task OneQuestionIsOpenAtATime()
    {
        using DeviceSessionsViewModel devices = await this.LoadedAsync().ConfigureAwait(true);

        devices.Rows[1].AskCommand.Execute(null);
        devices.Rows[2].AskCommand.Execute(null);
        Assert.Equal([false, false, true], devices.Rows.Select(static r => r.IsConfirming));

        devices.AskOthersCommand.Execute(null);
        Assert.DoesNotContain(devices.Rows, static r => r.IsConfirming);
        Assert.True(devices.IsConfirmingOthers);
        Assert.False(devices.ShowsSignOutOthers);

        devices.Rows[1].AskCommand.Execute(null);
        Assert.False(devices.IsConfirmingOthers);
    }

    [Fact]
    public async Task TheCurrentDeviceIsNeverRevoked()
    {
        using DeviceSessionsViewModel devices = await this.LoadedAsync().ConfigureAwait(true);
        DeviceSessionRowViewModel current = devices.Rows[0];

        current.AskCommand.Execute(null);
        Assert.False(current.IsConfirming);
        current.IsConfirming = true;
        await current.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
        this.AssertRevoked();

        devices.AskOthersCommand.Execute(null);
        await this.AllOthersAsync(devices).ConfigureAwait(true);

        this.AssertRevoked(_recent, _old);
    }

    [Theory]
    [InlineData(OpStatus.Ok)]
    [InlineData(OpStatus.NotFound)]
    public async Task ASignedOutOrUnknownDevice_LeavesTheList(OpStatus status)
    {
        _ = _session.RevokeOwnDeviceSessionAsync(_recent.DeviceSessionId, Arg.Any<CancellationToken>()).Returns(Task.FromResult(status));
        using DeviceSessionsViewModel devices = await this.LoadedAsync().ConfigureAwait(true);

        await SignOutAsync(devices.Rows[1]).ConfigureAwait(true);

        Assert.Equal([_current.DeviceSessionId, _old.DeviceSessionId], Ids(devices));
        this.AssertRevoked(_recent);
    }

    [Theory]
    [InlineData(OpStatus.Unavailable)]
    [InlineData(OpStatus.Forbidden)]
    public async Task AFailedSignOut_KeepsTheRow_AndSaysSo_UntilTheCardIsLeft(OpStatus status)
    {
        _ = _session.RevokeOwnDeviceSessionAsync(_recent.DeviceSessionId, Arg.Any<CancellationToken>()).Returns(Task.FromResult(status));
        using DeviceSessionsViewModel devices = await this.LoadedAsync().ConfigureAwait(true);
        DeviceSessionRowViewModel row = devices.Rows[1];

        await SignOutAsync(row).ConfigureAwait(true);

        Assert.Equal(3, devices.Rows.Count);
        Assert.True(row.HasError);
        Assert.False(row.IsConfirming);
        Assert.False(devices.IsBusy);

        row.AskCommand.Execute(null);
        Assert.False(row.HasError);
    }

    [Fact]
    public async Task WhileASignOutRuns_NoOtherStarts()
    {
        TaskCompletionSource<OpStatus> gate = new();
        _ = _session.RevokeOwnDeviceSessionAsync(_recent.DeviceSessionId, Arg.Any<CancellationToken>()).Returns(gate.Task);
        using DeviceSessionsViewModel devices = await this.LoadedAsync().ConfigureAwait(true);
        DeviceSessionRowViewModel other = devices.Rows[2];
        int redrawn = 0;
        other.PropertyChanged += (_, e) => redrawn += e.PropertyName?.Length == 0 ? 1 : 0;

        Task running = SignOutAsync(devices.Rows[1]);

        Assert.True(devices.IsBusy);
        Assert.False(other.IsIdle);
        Assert.Equal(1, redrawn);
        other.AskCommand.Execute(null);
        devices.AskOthersCommand.Execute(null);
        Assert.False(other.IsConfirming);
        Assert.False(devices.IsConfirmingOthers);

        other.IsConfirming = true;
        await other.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
        this.AssertRevoked(_recent);

        gate.SetResult(OpStatus.Ok);
        await running.ConfigureAwait(true);
        Assert.True(devices.IsIdle);
        Assert.True(other.IsIdle);
    }

    [Fact]
    public async Task AllOthers_WaitsBetweenTwo_ShowsWhatIsLeft_AndLoadsAgain()
    {
        _ = _session.RevokeOwnDeviceSessionAsync(_old.DeviceSessionId, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Unavailable));
        using DeviceSessionsViewModel devices = await this.LoadedAsync().ConfigureAwait(true);
        DeviceSessionRowViewModel failing = devices.Rows[2];
        DeviceSessionItem appeared = Item("Máy mới", daysSeen: 0);
        this.Lists(_current, _old, appeared);
        _session.ClearReceivedCalls();

        devices.AskOthersCommand.Execute(null);
        Task running = devices.SignOutOthersCommand.ExecuteAsync(null);

        this.AssertRevoked(_recent);
        _time.Advance(DeviceSessionsViewModel.RevokeSpacing - TimeSpan.FromMilliseconds(1));
        this.AssertRevoked(_recent);
        Assert.False(running.IsCompleted);
        _ = await _session.DidNotReceive().ListOwnDeviceSessionsAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);

        _time.Advance(TimeSpan.FromMilliseconds(1));
        await running.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        this.AssertRevoked(_recent, _old);
        _ = await _session.Received(1).ListOwnDeviceSessionsAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal([_current.DeviceSessionId, appeared.DeviceSessionId, _old.DeviceSessionId], Ids(devices));
        Assert.Same(failing, devices.Rows[2]);
        Assert.True(failing.HasError);
        Assert.True(devices.IsIdle);
        Assert.True(devices.ShowsSignOutOthers);
    }

    [Fact]
    public async Task AllOthers_SkipsADeviceThatIsCurrentByTheTimeItsTurnComes()
    {
        using DeviceSessionsViewModel devices = await this.LoadedAsync().ConfigureAwait(true);
        devices.AskOthersCommand.Execute(null);
        Task running = devices.SignOutOthersCommand.ExecuteAsync(null);

        this.Lists(_current, _old with { IsCurrent = true });
        await devices.LoadAsync().ConfigureAwait(true);
        _time.Advance(DeviceSessionsViewModel.RevokeSpacing);
        await running.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        this.AssertRevoked(_recent);
    }

    [Fact]
    public async Task WithNoOtherDevice_ThereIsNoSignOutOfAllOthers()
    {
        this.Lists(_current);
        using DeviceSessionsViewModel devices = await this.LoadedAsync().ConfigureAwait(true);

        Assert.False(devices.ShowsSignOutOthers);
    }

    [Fact]
    public async Task AFailedLoad_SaysSo_AndTheRetryShowsTheList()
    {
        TaskCompletionSource<(OpStatus, IReadOnlyList<DeviceSessionItem>)> retry = new();
        _ = _session.ListOwnDeviceSessionsAsync(Arg.Any<CancellationToken>()).Returns(
            Task.FromResult<(OpStatus, IReadOnlyList<DeviceSessionItem>)>((OpStatus.Unavailable, [])),
            retry.Task);
        using DeviceSessionsViewModel devices = await this.LoadedAsync().ConfigureAwait(true);

        Assert.True(devices.HasLoadError);
        Assert.False(devices.IsLoading);
        Assert.Empty(devices.Rows);

        Task retrying = devices.LoadCommand.ExecuteAsync(null);
        Assert.False(devices.HasLoadError);
        Assert.True(devices.IsLoading);
        retry.SetResult((OpStatus.Ok, [_current]));
        await retrying.ConfigureAwait(true);

        Assert.False(devices.HasLoadError);
        Assert.False(devices.IsLoading);
        Assert.Equal([_current.DeviceSessionId], Ids(devices));
    }

    [Fact]
    public async Task TheLatestLoadWins()
    {
        TaskCompletionSource<(OpStatus, IReadOnlyList<DeviceSessionItem>)> first = new();
        TaskCompletionSource<(OpStatus, IReadOnlyList<DeviceSessionItem>)> second = new();
        _ = _session.ListOwnDeviceSessionsAsync(Arg.Any<CancellationToken>()).Returns(first.Task, second.Task);
        using DeviceSessionsViewModel devices = new(_session, _loc, _time);

        Task older = devices.LoadAsync();
        Task newer = devices.LoadAsync();
        Assert.True(devices.IsLoading);
        second.SetResult((OpStatus.Ok, [_current]));
        await newer.ConfigureAwait(true);
        first.SetResult((OpStatus.Unavailable, [_old]));
        await older.ConfigureAwait(true);

        Assert.Equal([_current.DeviceSessionId], Ids(devices));
        Assert.False(devices.HasLoadError);
    }

    [Fact]
    public async Task AListAskedForBeforeASignOut_DoesNotBringTheDeviceBack()
    {
        using DeviceSessionsViewModel devices = await this.LoadedAsync().ConfigureAwait(true);
        TaskCompletionSource<(OpStatus, IReadOnlyList<DeviceSessionItem>)> late = new();
        _ = _session.ListOwnDeviceSessionsAsync(Arg.Any<CancellationToken>()).Returns(late.Task);
        Task loading = devices.LoadAsync();

        await SignOutAsync(devices.Rows[1]).ConfigureAwait(true);
        late.SetResult((OpStatus.Ok, [_current, _recent, _old]));
        await loading.ConfigureAwait(true);

        Assert.Equal([_current.DeviceSessionId, _old.DeviceSessionId], Ids(devices));
    }

    [Fact]
    public async Task Disposing_StopsTheSignOutOfAllOthers()
    {
        DeviceSessionsViewModel devices = await this.LoadedAsync().ConfigureAwait(true);
        devices.AskOthersCommand.Execute(null);
        Task running = devices.SignOutOthersCommand.ExecuteAsync(null);

        devices.Dispose();
        await running.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        _time.Advance(DeviceSessionsViewModel.RevokeSpacing);

        this.AssertRevoked(_recent);
    }

    private static DeviceSessionItem Item(string name, int daysSeen, bool current = false)
        => new(Guid.CreateVersion7(), name, s_now.AddDays(-10), s_now.AddDays(daysSeen), current);

    private static Guid[] Ids(DeviceSessionsViewModel devices) => [.. devices.Rows.Select(static r => r.Item.DeviceSessionId)];

    private static Task SignOutAsync(DeviceSessionRowViewModel row)
    {
        row.AskCommand.Execute(null);
        return row.ConfirmCommand.ExecuteAsync(null);
    }

    private void Lists(params DeviceSessionItem[] items)
        => _ = _session.ListOwnDeviceSessionsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, IReadOnlyList<DeviceSessionItem>)>((OpStatus.Ok, items)));

    private async Task<DeviceSessionsViewModel> LoadedAsync()
    {
        DeviceSessionsViewModel devices = new(_session, _loc, _time);
        await devices.LoadAsync().ConfigureAwait(true);
        return devices;
    }

    private async Task AllOthersAsync(DeviceSessionsViewModel devices)
    {
        Task running = devices.SignOutOthersCommand.ExecuteAsync(null);
        _time.Advance(DeviceSessionsViewModel.RevokeSpacing);
        await running.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
    }

    // Exactly these devices were asked to be signed out, in this order.
    private void AssertRevoked(params DeviceSessionItem[] expected)
        =>
        Assert.Equal(
            expected.Select(static i => i.DeviceSessionId),
            _session.ReceivedCalls()
                .Where(static c => c.GetMethodInfo().Name == nameof(IDeviceSessionWorkspaceSession.RevokeOwnDeviceSessionAsync))
                .Select(static c => (Guid)c.GetArguments()[0]!));
}
