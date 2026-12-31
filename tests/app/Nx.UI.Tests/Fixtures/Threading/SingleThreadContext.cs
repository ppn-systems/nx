// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.UI.Tests.Fixtures.Threading;

/// <summary>A dedicated thread that pumps posted callbacks, installing itself as the current SynchronizationContext.</summary>
internal sealed class SingleThreadContext : SynchronizationContext, IDisposable
{
    [ThreadStatic]
    private static SingleThreadContext? s_ofThisThread;

    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];
    private readonly Thread _thread;

    public SingleThreadContext()
    {
        this._thread = new Thread(this.Pump) { IsBackground = true, Name = "test-sync-context" };
        this._thread.Start();
        this.ThreadId = this._thread.ManagedThreadId;
    }

    /// <summary>Gets the context whose thread is running, or null on any other thread.</summary>
    public static SingleThreadContext? OfCurrentThread => s_ofThisThread;

    public int ThreadId { get; }

    public override void Post(SendOrPostCallback d, object? state)
    {
        try
        {
            this._queue.Add((d, state));
        }
        catch (InvalidOperationException)
        {
            // Posted by background work that outlived the test: there is no UI left to run it.
        }
    }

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
                        if (t.IsCanceled)
                        {
                            _ = tcs.TrySetCanceled();
                        }
                        else if (t.IsFaulted)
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
        s_ofThisThread = this;
        foreach ((SendOrPostCallback callback, object? state) in this._queue.GetConsumingEnumerable())
        {
            callback(state);
        }
    }
}
