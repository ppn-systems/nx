// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Storage.LocalStore;

/// <summary>
/// Runs each work item at once on the caller, for a store in memory: nothing in it waits for a disk, so the returned task
/// is complete.
/// </summary>
internal sealed class LocalStoreInlineRunner(Action<Exception> faulted) : LocalStoreRunner
{
    private readonly Lock _lock = new();
    private bool _completed;

    /// <inheritdoc />
    public override bool HasWaiting => false;

    /// <inheritdoc />
    public override Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> body, CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
        {
            return Task.FromCanceled<T>(ct);
        }

        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_completed, typeof(DiskLocalWorkspaceStore));
            Task<T> done;
            try
            {
                done = body(ct);
            }
#pragma warning disable CA1031 // The exception is relayed to the caller through the task, as the queue does.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                done = Task.FromException<T>(ex);
            }

            // A body that is an async method hands its exception back in the task instead of throwing it.
            if (done.Exception?.InnerException is { } error)
            {
                faulted(error);
            }

            return done;
        }
    }

    /// <inheritdoc />
    public override Task CompleteAsync()
    {
        lock (_lock)
        {
            _completed = true;
        }

        return Task.CompletedTask;
    }
}
