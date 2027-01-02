// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// Gathers a burst of pushes into one call: the first signal starts the wait, and the next ones neither start another nor
/// push it back, so a busy stream cannot starve the page. Single-threaded use (WebAssembly); no locks.
/// </summary>
public sealed class BurstTimer : IDisposable
{
    /// <summary>How long a burst is gathered before the call.</summary>
    public static readonly TimeSpan Delay = TimeSpan.FromSeconds(1);

    private readonly Func<Task> _gathered;
    private readonly ITimer _timer;
    private bool _waiting;
    private bool _disposed;

    /// <summary>Initializes the timer.</summary>
    /// <param name="time">The clock of the wait.</param>
    /// <param name="gathered">Called once for each burst.</param>
    public BurstTimer(TimeProvider time, Func<Task> gathered)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(gathered);
        _gathered = gathered;
        _timer = time.CreateTimer(_ => this.Fire(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Notes one push; does nothing after <see cref="Dispose"/>.</summary>
    public void Signal()
    {
        if (!_waiting && !_disposed)
        {
            _waiting = true;
            _ = _timer.Change(Delay, Timeout.InfiniteTimeSpan);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
    }

    // The flag goes first: a push that arrives during the call starts the next wait.
    private void Fire()
    {
        _waiting = false;
        if (!_disposed)
        {
            _ = _gathered();
        }
    }
}
