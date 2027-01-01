// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Storage.LocalStore;

/// <summary>Runs the work items of a store one at a time, in call order.</summary>
internal abstract class LocalStoreRunner
{
    /// <summary>Whether work waits behind the item that is running.</summary>
    public abstract bool HasWaiting { get; }

    /// <summary>Runs <paramref name="body"/> in its turn and returns its result.</summary>
    /// <exception cref="ObjectDisposedException">No further work is accepted.</exception>
    public abstract Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> body, CancellationToken ct);

    /// <summary>Runs <paramref name="body"/> in its turn.</summary>
    /// <exception cref="ObjectDisposedException">No further work is accepted.</exception>
    public Task RunAsync(Func<CancellationToken, Task> body, CancellationToken ct)
        => this.RunAsync<bool>(async workerCt =>
        {
            await body(workerCt).ConfigureAwait(false);
            return true;
        }, ct);

    /// <summary>Stops accepting work and completes when every accepted item has run.</summary>
    public abstract Task CompleteAsync();
}
