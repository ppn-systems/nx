// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using NSubstitute;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace.Connection;
using Xunit;

namespace Nx.UI.Tests.Workspace;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class WorkspaceConnectionTests
{
    private readonly IWorkspaceSession _session =
        Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();

    private readonly List<bool> _reconnecting = [];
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
        Assert.Equal([false, false, true, false], _reconnecting);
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
        Assert.Equal([false], _reconnecting);
    }

    private WorkspaceConnection Create(IUIDispatcher? dispatcher = null)
    {
        _ = this.Source.ConnectionState.Returns(WorkspaceConnectionState.Connected);
        return new WorkspaceConnection(
            _session,
            dispatcher ?? new SynchronousUIDispatcher(),
            _reconnecting.Add,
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
