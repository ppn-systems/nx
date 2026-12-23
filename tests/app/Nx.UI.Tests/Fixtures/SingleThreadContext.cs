// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Tests.Fixtures;

/// <summary>A dedicated thread that pumps posted callbacks, installing itself as the current SynchronizationContext.</summary>
internal sealed class SingleThreadContext : SynchronizationContext, IDisposable
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];
    private readonly Thread _thread;

    public SingleThreadContext()
    {
        this._thread = new Thread(this.Pump) { IsBackground = true, Name = "test-sync-context" };
        this._thread.Start();
        this.ThreadId = this._thread.ManagedThreadId;
    }

    public int ThreadId { get; }

    public override void Post(SendOrPostCallback d, object? state) => this._queue.Add((d, state));

    public Task<T> RunAsync<T>(Func<Task<T>> body)
    {
        TaskCompletionSource<T> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        this.Post(
            _ =>
            {
                Task<T> task = body();
                _ = task.ContinueWith(
                    t =>
                    {
                        if (t.IsFaulted)
                        {
                            _ = tcs.TrySetException(t.Exception.InnerExceptions);
                        }
                        else
                        {
                            _ = tcs.TrySetResult(t.Result);
                        }
                    },
                    TaskScheduler.Default);
            },
            null);
        return tcs.Task;
    }

    public void Dispose()
    {
        this._queue.CompleteAdding();
        this._thread.Join();
        this._queue.Dispose();
    }

    private void Pump()
    {
        SetSynchronizationContext(this);
        foreach ((SendOrPostCallback callback, object? state) in this._queue.GetConsumingEnumerable())
        {
            callback(state);
        }
    }
}
