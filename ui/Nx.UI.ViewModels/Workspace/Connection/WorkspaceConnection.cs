// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;

namespace Nx.UI.ViewModels.Workspace.Connection;

/// <summary>
/// The connection of one workspace: whether the session is online, and the resync after the connection came back.
/// One resync runs at a time.
/// </summary>
/// <remarks>Public so the test assembly can reach it without <c>InternalsVisibleTo</c>; not part of the app's API surface.</remarks>
public sealed class WorkspaceConnection : IDisposable
{
    private readonly IUIDispatcher _dispatcher;
    private readonly ISessionConnectionWorkspaceSession? _connection;
    private readonly Action<WorkspaceConnectionState> _stateChanged;
    private readonly Action _dropped;
    private readonly Func<CancellationToken, Task> _resync;
    private int _resyncRunning;
    private bool _connectionDroppedDuringResync;
    private bool _disposed;

    /// <summary>Follows the connection of <paramref name="session"/>, when it has one.</summary>
    /// <param name="session">The session of the workspace.</param>
    /// <param name="dispatcher">Where the state changes are handled.</param>
    /// <param name="stateChanged">Told the state of the connection, now and on every change.</param>
    /// <param name="dropped">Run when the connection is no longer there.</param>
    /// <param name="resync">Loads everything again after the connection came back.</param>
    public WorkspaceConnection(
        IWorkspaceSession session,
        IUIDispatcher dispatcher,
        Action<WorkspaceConnectionState> stateChanged,
        Action dropped,
        Func<CancellationToken, Task> resync)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(stateChanged);
        ArgumentNullException.ThrowIfNull(dropped);
        ArgumentNullException.ThrowIfNull(resync);

        _dispatcher = dispatcher;
        _stateChanged = stateChanged;
        _dropped = dropped;
        _resync = resync;

        if (session is ISessionConnectionWorkspaceSession connection)
        {
            _connection = connection;
            connection.ConnectionStateChanged += this.OnConnectionStateChanged;
            stateChanged(connection.ConnectionState);
        }
    }

    /// <summary>True when the session has no connection capability or its state is connected.</summary>
    public bool IsOnline
        => _connection is null || _connection.ConnectionState == WorkspaceConnectionState.Connected;

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _connection?.ConnectionStateChanged -= this.OnConnectionStateChanged;
    }

    private void OnConnectionStateChanged(WorkspaceConnectionState state)
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            _stateChanged(state);
            if (state == WorkspaceConnectionState.Connected)
            {
                _ = this.ResyncAfterReconnectAsync();
                return;
            }

            _connectionDroppedDuringResync = _resyncRunning == 1;
            _dropped();
        });

    private async Task ResyncAfterReconnectAsync()
    {
        if (Interlocked.Exchange(ref _resyncRunning, 1) == 1)
        {
            return;
        }

        try
        {
            // A restore that came while the resync of the dropped connection was still ending is run afterwards.
            do
            {
                _connectionDroppedDuringResync = false;
                await _resync(CancellationToken.None).ConfigureAwait(true);
            }
            while (_connectionDroppedDuringResync && !_disposed && this.IsOnline);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A failed resync keeps the data already shown; the next reconnect tries again.
        }
        finally
        {
            _ = Interlocked.Exchange(ref _resyncRunning, 0);
        }
    }
}
