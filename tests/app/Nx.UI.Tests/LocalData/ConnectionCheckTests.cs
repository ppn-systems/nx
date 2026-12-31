// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.LocalData;

/// <summary>
/// A return to the app reaches a closed account wherever its session waits, over the real gateway and sessions. The
/// clock never moves after the start, so only the return can end a wait.
/// </summary>
[Collection("Headless")]
public sealed class ConnectionCheckTests : IDisposable
{
    private readonly ClosedDataHarness _app = new();

    public void Dispose() => _app.Dispose();

    [SingleThreadFact]
    public async Task AHeldAccountInTheBackoff_IsReached()
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        _app.IsOnline = false;
        AppShellViewModel shell = _app.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await Task.Delay(200).ConfigureAwait(true);
            _app.IsOnline = true;

            shell.SetAppInFront(true);

            await _app.UntilAsync(() => shell.ActiveWorkspace is not null).ConfigureAwait(true);
        }
    }

    // The link died while the app did not run: it still calls itself up, until the check finds that nothing answers.
    [SingleThreadTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ADeadLinkThatCallsItselfUp_DoesNotStartTheFifteenMinutesAgain(bool windowComesToFront)
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        AppShellViewModel shell = _app.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await _app.UntilAsync(() => shell.ActiveWorkspace is not null).ConfigureAwait(true);
            TaskCompletionSource<bool> ping = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = _app.Socket.PingAsync(Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).Returns(ping.Task);
            if (windowComesToFront)
            {
                shell.SetAppInFront(false);
            }

            // A sleep of ten minutes: the date counts it.
            _app.Time.DateChange = TimeSpan.FromMinutes(10);
            if (windowComesToFront)
            {
                shell.SetAppInFront(true);
            }

            // The watch looks twice more while the ping is not answered.
            await _app.AdvanceAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            await _app.AdvanceAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            _app.IsOnline = false;
            ping.SetResult(false);
            await _app.SettleAsync().ConfigureAwait(true);
            Assert.NotNull(shell.ActiveWorkspace);

            await _app.AdvanceAsync(TimeSpan.FromMinutes(5)).ConfigureAwait(true);

            Assert.Null(shell.ActiveWorkspace);
            Assert.True(shell.IsShowingClosedData);
        }
    }

    // A system may slow the timers of an app: each look then follows a gap, and a live link must still count.
    [SingleThreadFact]
    public async Task ALiveLinkUnderASlowTimer_StaysOpen()
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        AppShellViewModel shell = _app.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await _app.UntilAsync(() => shell.ActiveWorkspace is not null).ConfigureAwait(true);
            WorkspaceViewModel workspace = shell.ActiveWorkspace!;

            for (int i = 1; i <= 100; i++)
            {
                _app.Time.DateChange = TimeSpan.FromSeconds(10 * i);
                await _app.AdvanceAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(true);
            }

            // Not one that closed and came back.
            Assert.Same(workspace, shell.ActiveWorkspace);
        }
    }

    [SingleThreadFact]
    public async Task AHeldAccountThatWaitsToAskForItsValueAgain_IsReached()
    {
        _ = await _app.SignInAndLeaveDraftAsync("acme", "bản nháp").ConfigureAwait(true);
        _app.ShareRefusal = OpStatus.Fault;
        int asked = _app.ShareRequests;
        AppShellViewModel shell = _app.Shell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.RestoreLastSessionAsync().ConfigureAwait(true);
            await _app.UntilAsync(() => _app.ShareRequests > asked).ConfigureAwait(true);
            await Task.Delay(200).ConfigureAwait(true);
            Assert.Null(shell.ActiveWorkspace);
            _app.ShareRefusal = null;

            shell.SetAppInFront(true);

            await _app.UntilAsync(() => shell.ActiveWorkspace is not null).ConfigureAwait(true);
        }
    }
}
