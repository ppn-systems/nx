// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Web.ViewModels.Screens;

/// <summary>
/// The 60 s re-read of the pages that show who can receive customers: online state and unanswered counts send no event.
/// The screen disposes it when its page is left.
/// </summary>
internal sealed class PeriodicRefresh : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(60);

    private readonly ITimer _timer;

    public PeriodicRefresh(TimeProvider time, Func<Task> refresh)
        => _timer = time.CreateTimer(_ => _ = refresh(), null, Interval, Interval);

    public void Dispose() => _timer.Dispose();
}
