// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading.Tasks;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.ViewModels.Shell.Scopes;

/// <summary>
/// The life of one attached session: its workspace and the shell's subscriptions to the session's connection, which end
/// together and only once.
/// </summary>
/// <remarks>Public so the test assembly can reach it without <c>InternalsVisibleTo</c>; not part of the app's API surface.</remarks>
public sealed class WorkspaceScope : IAsyncDisposable
{
    private readonly IUIDispatcher _dispatcher;
    private readonly Action<WorkspaceScope> _sessionEnded;
    private readonly Action<WorkspaceScope> _reconnected;
    private ISessionConnectionWorkspaceSession? _connection;
    private bool _disposed;

    /// <summary>Initializes a new <see cref="WorkspaceScope"/>; <see cref="Watch"/> starts the subscriptions.</summary>
    /// <param name="workspace">The workspace of the session; disposed with the scope.</param>
    /// <param name="dispatcher">Moves the connection events to the UI thread.</param>
    /// <param name="sessionEnded">Invoked on the UI thread when the server ended the session.</param>
    /// <param name="reconnected">Invoked on the UI thread when the connection came back.</param>
    public WorkspaceScope(
        WorkspaceViewModel workspace,
        IUIDispatcher dispatcher,
        Action<WorkspaceScope> sessionEnded,
        Action<WorkspaceScope> reconnected)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(sessionEnded);
        ArgumentNullException.ThrowIfNull(reconnected);

        this.Workspace = workspace;
        _dispatcher = dispatcher;
        _sessionEnded = sessionEnded;
        _reconnected = reconnected;
    }

    /// <summary>The workspace of the session.</summary>
    public WorkspaceViewModel Workspace { get; }

    /// <summary>True until the workspace finished its first load and could be shown.</summary>
    public bool IsLoading { get; set; } = true;

    /// <summary>True while the server's lists are read behind a workspace that already shows the stored ones.</summary>
    public bool IsReadingServer { get; set; }

    /// <summary>When the account last had an authenticated connection; <see langword="null"/> for one that never closes.</summary>
    public AliveMark? LastAlive { get; set; }

    /// <summary>
    /// The session's count of proofs when a time without a look at <see cref="LastAlive"/> was noticed; only a greater
    /// count restarts it. <see langword="null"/> while no such time is open.
    /// </summary>
    public long? ProofsAtGap { get; set; }

    /// <summary>The scope key of the account.</summary>
    public string ScopeKey => this.Workspace.Account.ScopeKey;

    /// <summary>
    /// Subscribes to the session's connection, if it has one. A session the server ended before this call is reported too.
    /// </summary>
    public void Watch()
    {
        if (_disposed || _connection is not null || this.Workspace.Session is not ISessionConnectionWorkspaceSession connection)
        {
            return;
        }

        _connection = connection;
        connection.SessionEnded += this.OnSessionEnded;
        connection.ConnectionStateChanged += this.OnConnectionStateChanged;
        if (connection.ConnectionState == WorkspaceConnectionState.SignedOut)
        {
            this.OnSessionEnded();
        }
    }

    /// <summary>Ends the subscriptions and disposes the workspace; a second call does nothing.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_connection is not null)
        {
            _connection.SessionEnded -= this.OnSessionEnded;
            _connection.ConnectionStateChanged -= this.OnConnectionStateChanged;
            _connection = null;
        }

        await this.Workspace.DisposeAsync().ConfigureAwait(true);
    }

    private void OnSessionEnded() => _dispatcher.Post(() => _sessionEnded(this));

    private void OnConnectionStateChanged(WorkspaceConnectionState state)
    {
        if (state != WorkspaceConnectionState.Connected)
        {
            return;
        }

        _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                _reconnected(this);
            }
        });
    }
}
