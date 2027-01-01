// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using NSubstitute;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace.Connection;
using Xunit;

namespace Nx.UI.Tests.Workspace.Loading;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class WorkspaceConnectionTests
{
    private readonly IWorkspaceSession _session =
        Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();

    private readonly List<WorkspaceConnectionState> _states = [];
    private readonly List<TaskCompletionSource> _resyncs = [];
    private int _dropped;

    private ISessionConnectionWorkspaceSession Source => (ISessionConnectionWorkspaceSession)_session;

    [Fact]
    public void RestoresWhileAResyncRuns_StartNoSecondOne()
    {
        using WorkspaceConnection connection = this.Create();

        this.Raise(WorkspaceConnectionState.Connected);
        this.Raise(WorkspaceConnectionState.Connected);

        _ = Assert.Single(_resyncs);
        _resyncs[0].SetResult();
        _ = Assert.Single(_resyncs);
    }

    [Fact]
    public void ADropDuringAResync_RunsItAgainOnceTheConnectionIsBack()
    {
        using WorkspaceConnection connection = this.Create();
        this.Raise(WorkspaceConnectionState.Connected);

        this.Raise(WorkspaceConnectionState.Reconnecting);
        this.Raise(WorkspaceConnectionState.Connected);
        _ = Assert.Single(_resyncs);
        _resyncs[0].SetResult();

        Assert.Equal(2, _resyncs.Count);
        _resyncs[1].SetResult();
        Assert.Equal(2, _resyncs.Count);
        Assert.Equal(1, _dropped);
        Assert.Equal([WorkspaceConnectionState.Connected, WorkspaceConnectionState.Connected, WorkspaceConnectionState.Reconnecting, WorkspaceConnectionState.Connected], _states);
    }

    [Fact]
    public void AfterAFailedResync_TheNextRestoreRunsOneAgain()
    {
        using WorkspaceConnection connection = this.Create();
        this.Raise(WorkspaceConnectionState.Connected);
        _resyncs[0].SetException(new InvalidOperationException("synthetic"));

        this.Raise(WorkspaceConnectionState.Connected);

        Assert.Equal(2, _resyncs.Count);
    }

    [Fact]
    public void AStateChangeStillQueuedAtDispose_DoesNothing()
    {
        QueuedUIDispatcher dispatcher = new();
        WorkspaceConnection connection = this.Create(dispatcher);
        this.Raise(WorkspaceConnectionState.Connected);

        connection.Dispose();
        dispatcher.RunAll();

        Assert.Empty(_resyncs);
        Assert.Equal([WorkspaceConnectionState.Connected], _states);
    }

    private WorkspaceConnection Create(IUIDispatcher? dispatcher = null)
    {
        _ = this.Source.ConnectionState.Returns(WorkspaceConnectionState.Connected);
        return new WorkspaceConnection(
            _session,
            dispatcher ?? new FakeSynchronousUIDispatcher(),
            _states.Add,
            () => _dropped++,
            _ =>
            {
                // Completed by the test, on its own thread, so what follows runs before SetResult returns.
                TaskCompletionSource resync = new();
                _resyncs.Add(resync);
                return resync.Task;
            });
    }

    private void Raise(WorkspaceConnectionState state)
    {
        _ = this.Source.ConnectionState.Returns(state);
        this.Source.ConnectionStateChanged += NSubstitute.Raise.Event<Action<WorkspaceConnectionState>>(state);
    }
}
