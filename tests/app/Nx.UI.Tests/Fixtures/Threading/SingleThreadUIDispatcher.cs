// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.UI.Core.Platform.Abstractions;

namespace Nx.UI.Tests.Fixtures.Threading;

/// <summary>
/// The UI thread of the app, for a test that runs on one thread (<see cref="SingleThreadFactAttribute"/>): a post from
/// that thread runs at once, a post from background work waits until the test awaits.
/// </summary>
internal sealed class SingleThreadUIDispatcher : IUIDispatcher
{
    private readonly SingleThreadContext _context = SingleThreadContext.OfCurrentThread
        ?? throw new InvalidOperationException("Mark the test with [SingleThreadFact] or [SingleThreadTheory].");

    public void Post(Action action)
    {
        if (SingleThreadContext.OfCurrentThread == _context)
        {
            action();
        }
        else
        {
            _context.Post(static state => ((Action)state!)(), action);
        }
    }
}
