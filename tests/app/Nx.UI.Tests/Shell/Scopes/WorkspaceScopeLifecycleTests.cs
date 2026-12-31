// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Shell.Scopes;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Shell.Scopes;

[Collection("Headless")]
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; each scope or shell is disposed by the test.")]
public sealed class WorkspaceScopeLifecycleTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task SignOut_DisposesTheScopeOnce_AndLeavesNoSubscription()
    {
        ConnectedSessionProbe probe = new();
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(probe.Session).ConfigureAwait(true);
            Assert.NotEqual(0, probe.Subscriptions);

            await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.Equal(1, probe.Disposals);
            Assert.Equal(0, probe.Subscriptions);
        }

        Assert.Equal(1, probe.Disposals);
    }

    [Fact]
    public async Task SigningInToTheSameAccountAgain_DisposesTheOldScopeOnce_AndKeepsTheNewOne()
    {
        ConnectedSessionProbe old = new();
        ConnectedSessionProbe replacement = new();
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(old.Session).ConfigureAwait(true);
            await shell.AttachSessionAsync(replacement.Session).ConfigureAwait(true);

            Assert.Equal(1, old.Disposals);
            Assert.Equal(0, old.Subscriptions);
            old.EndSession();
            Assert.Same(replacement.Session, shell.ActiveWorkspace?.Session);
            Assert.Equal(0, replacement.Disposals);
        }

        Assert.Equal(1, old.Disposals);
        Assert.Equal(1, replacement.Disposals);
        Assert.Equal(0, replacement.Subscriptions);
    }

    [Fact]
    public async Task LosingTheSession_DisposesTheScopeOnce_AndLeavesNoSubscription()
    {
        ConnectedSessionProbe probe = new();
        AppShellViewModel shell = this.CreateShell();
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(probe.Session).ConfigureAwait(true);

            probe.EndSession();
            probe.EndSession();

            Assert.Null(shell.ActiveWorkspace);
            Assert.Equal(1, probe.Disposals);
            Assert.Equal(0, probe.Subscriptions);
        }

        Assert.Equal(1, probe.Disposals);
    }

    [Fact]
    public async Task Scope_ReportsAReconnect_OnlyWhenConnected_AndNothingAfterDisposal()
    {
        ConnectedSessionProbe probe = new();
        int ended = 0;
        int reconnected = 0;
        WorkspaceScope scope = this.CreateScope(probe, _ => ended++, _ => reconnected++);
        await using (scope.ConfigureAwait(true))
        {
            scope.Watch();
            scope.Watch();

            probe.ChangeState(WorkspaceConnectionState.Reconnecting);
            Assert.Equal(0, reconnected);
            probe.ChangeState(WorkspaceConnectionState.Connected);
            Assert.Equal(1, reconnected);

            await scope.DisposeAsync().ConfigureAwait(true);
            probe.ChangeState(WorkspaceConnectionState.Connected);
            probe.EndSession();

            Assert.Equal(1, reconnected);
            Assert.Equal(0, ended);
        }

        Assert.Equal(1, probe.Disposals);
    }

    [Fact]
    public async Task Watch_ReportsASessionThatEndedBeforeIt()
    {
        ConnectedSessionProbe probe = new(state: WorkspaceConnectionState.SignedOut);
        WorkspaceScope? reported = null;
        WorkspaceScope scope = this.CreateScope(probe, s => reported = s, _ => { });
        await using (scope.ConfigureAwait(true))
        {
            scope.Watch();

            Assert.Same(scope, reported);
        }
    }

    private WorkspaceScope CreateScope(ConnectedSessionProbe probe, Action<WorkspaceScope> ended, Action<WorkspaceScope> reconnected)
    {
        FakeSynchronousUIDispatcher dispatcher = new();
        WorkspaceViewModel workspace = new(probe.Session, dispatcher, new LocalizationService(), new FakeFilePickerService(), _time);
        return new WorkspaceScope(workspace, dispatcher, ended, reconnected);
    }

    private AppShellViewModel CreateShell()
        => FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), _time, startInWorkspace: false, localization: new LocalizationService());
}
