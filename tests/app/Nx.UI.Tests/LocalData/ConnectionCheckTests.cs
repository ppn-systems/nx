// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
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
            _ = _app.Socket.PingAsync(Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).Returns(true);

            shell.SetAppInFront(true);

            await _app.UntilAsync(() => shell.ActiveWorkspace is not null).ConfigureAwait(true);
        }
    }
}
