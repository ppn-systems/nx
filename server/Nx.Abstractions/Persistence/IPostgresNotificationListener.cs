// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Abstractions.Persistence;

/// <summary>
/// Resilient PostgreSQL <c>LISTEN</c> helper: one dedicated connection, automatic reconnect with backoff,
/// and a catch-up callback after every (re)connect because PostgreSQL drops NOTIFY for disconnected listeners.
/// </summary>
public interface IPostgresNotificationListener
{
    /// <summary>
    /// Listens on <paramref name="channels"/> until <paramref name="ct"/> is cancelled.
    /// </summary>
    /// <param name="channels">Channel names matching <c>^[a-z_][a-z0-9_]{0,62}$</c>.</param>
    /// <param name="onNotification">Invoked with (channel, payload) for each notification.</param>
    /// <param name="onConnected">Catch-up scan invoked after every successful (re)connect.</param>
    /// <param name="ct">Cancellation token.</param>
    Task RunAsync(
        IReadOnlyList<string> channels,
        Func<string, string, CancellationToken, Task> onNotification,
        Func<CancellationToken, Task> onConnected,
        CancellationToken ct);
}
