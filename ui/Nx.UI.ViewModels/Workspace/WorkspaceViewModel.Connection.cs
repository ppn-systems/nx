// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.ViewModels.Workspace;

public sealed partial class WorkspaceViewModel
{
    private ISessionConnectionWorkspaceSession? _connection;
    private int _resyncRunning;

    /// <summary>True exactly while the session is restoring or re-establishing its connection.</summary>
    [ObservableProperty]
    public partial bool IsReconnecting { get; set; }

    /// <summary>True when the session has no connection capability or its state is connected.</summary>
    private bool IsSessionOnline
        => _connection is null || _connection.ConnectionState == WorkspaceConnectionState.Connected;

    private void AttachConnection()
    {
        if (_session is not ISessionConnectionWorkspaceSession connection)
        {
            return;
        }

        _connection = connection;
        connection.ConnectionStateChanged += this.OnConnectionStateChanged;
        this.IsReconnecting = connection.ConnectionState == WorkspaceConnectionState.Reconnecting;
    }

    private void DetachConnection() => _connection?.ConnectionStateChanged -= this.OnConnectionStateChanged;

    private void OnConnectionStateChanged(WorkspaceConnectionState state)
        => _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            this.IsReconnecting = state == WorkspaceConnectionState.Reconnecting;
            if (state == WorkspaceConnectionState.Connected)
            {
                _ = this.ResyncAfterReconnectAsync();
            }
        });

    private async Task ResyncAfterReconnectAsync()
    {
        if (Interlocked.Exchange(ref _resyncRunning, 1) == 1)
        {
            return;
        }

        try
        {
            await this.LoadNetworkWorkspaceAsync(true, CancellationToken.None).ConfigureAwait(true);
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
