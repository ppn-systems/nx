// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace Nx.UI.Storage.LocalStore;

/// <summary>Runs work items one at a time, in call order, on one dedicated thread with no synchronization context.</summary>
internal sealed class LocalStoreWorkQueue
{
    private readonly Channel<Func<Task>> _queue = Channel.CreateUnbounded<Func<Task>>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false, AllowSynchronousContinuations = false });
    private readonly TaskCompletionSource _workerDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Thread _worker;
    private readonly Action<Exception> _faulted;

    /// <summary>Starts the worker thread and blocks until it is running.</summary>
    /// <param name="scopeKey">Account scope, used in the thread name.</param>
    /// <param name="faulted">Told of every exception a work item ends with, before its caller is.</param>
    public LocalStoreWorkQueue(string scopeKey, Action<Exception> faulted)
    {
        _faulted = faulted;
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _worker = new Thread(() => this.WorkerLoop(started))
        {
            IsBackground = true,
            Name = "Nx.LocalStore." + scopeKey,
        };
        _worker.Start();
        started.Task.GetAwaiter().GetResult();
    }

    /// <summary>Whether work waits behind the item that is running.</summary>
    public bool HasWaiting => _queue.Reader.TryPeek(out _);

    /// <summary>Queues <paramref name="body"/> and returns its result.</summary>
    /// <exception cref="ObjectDisposedException">The queue no longer accepts work.</exception>
    public Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> body, CancellationToken ct)
    {
        TaskCompletionSource<T> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (ct.IsCancellationRequested)
        {
            _ = tcs.TrySetCanceled(ct);
            return tcs.Task;
        }

        CancellationTokenRegistration registration = ct.CanBeCanceled
            ? ct.Register(static state => ((TaskCompletionSource<T>)state!).TrySetCanceled(), tcs)
            : default;

        async Task Item()
        {
            try
            {
                if (tcs.Task.IsCompleted || ct.IsCancellationRequested)
                {
                    _ = tcs.TrySetCanceled(ct);
                    return;
                }

                T result = await body(ct).ConfigureAwait(false);
                _ = tcs.TrySetResult(result);
            }
            catch (OperationCanceledException ex)
            {
                _ = tcs.TrySetCanceled(ex.CancellationToken);
            }
#pragma warning disable CA1031 // The exception is relayed to the caller through the task.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                _faulted(ex);
                _ = tcs.TrySetException(ex);
            }
            finally
            {
                await registration.DisposeAsync().ConfigureAwait(false);
            }
        }

        if (!_queue.Writer.TryWrite(Item))
        {
            _ = registration.Unregister();
            throw new ObjectDisposedException(nameof(DiskLocalWorkspaceStore));
        }

        return tcs.Task;
    }

    /// <summary>Queues <paramref name="body"/>.</summary>
    /// <exception cref="ObjectDisposedException">The queue no longer accepts work.</exception>
    public Task RunAsync(Func<CancellationToken, Task> body, CancellationToken ct)
        => this.RunAsync<bool>(async workerCt =>
        {
            await body(workerCt).ConfigureAwait(false);
            return true;
        }, ct);

    /// <summary>Stops accepting work and completes when every queued item has run.</summary>
    public Task CompleteAsync()
    {
        _ = _queue.Writer.TryComplete();
        return _workerDone.Task;
    }

    private void WorkerLoop(TaskCompletionSource started)
    {
        _ = started.TrySetResult();
        try
        {
            // No SynchronizationContext on this thread: awaits inside work items continue on the worker.
            IAsyncEnumerator<Func<Task>> items = _queue.Reader.ReadAllAsync().GetAsyncEnumerator();
            while (items.MoveNextAsync().AsTask().GetAwaiter().GetResult())
            {
                Func<Task> item = items.Current;
                try
                {
                    item().GetAwaiter().GetResult();
                }
#pragma warning disable CA1031 // The worker must survive any single work item.
                catch (Exception)
#pragma warning restore CA1031
                {
                    // Work items report their own outcome through their TaskCompletionSource.
                }
            }
        }
        finally
        {
            _ = _workerDone.TrySetResult();
        }
    }
}
