// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.UI.Tests.Fixtures.Threading;

/// <summary>
/// Holds what is posted until the test runs it, as the UI thread of the app does. For tests where a request answers on
/// another thread: run it only while the test's own call into the view model is parked or done.
/// </summary>
internal sealed class QueuedUIDispatcher : IUIDispatcher
{
    private readonly ConcurrentQueue<Action> _queue = new();

    public void Post(Action action) => _queue.Enqueue(action);

    public void RunAll()
    {
        while (_queue.TryDequeue(out Action? action))
        {
            action();
        }
    }
}
