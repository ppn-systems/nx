// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Satellites.Runtime.Hosting;

/// <summary>
/// The time a connector has after the stop signal. At worst the runs take <see cref="RunBudget"/> (30 s: a provider call may
/// finish for <see cref="DrainTime"/>, 15 s, then up to two outcome writes and the release of the unstarted jobs, each
/// <see cref="WriteLimit"/>, 5 s) and closing the sessions takes <see cref="SessionCloseBudget"/> (10 s): 40 s in all.
/// Commands and marker pushes a connector runs beside its sends fit the same budget: a call drains for 15 s, then a
/// recall or a friend command makes two writes (25 s), and a marker pass one write and one release of the unreached rows (25 s).
/// <c>stop_grace_period</c> in <c>deploy/docker-compose.yml</c> is 45 s, which leaves 5 s of margin. Change them together. An idle connector waits for none of this.
/// </summary>
public static class ShutdownTiming
{
    /// <summary>How long a provider call that already started may still run after the stop signal.</summary>
    public static readonly TimeSpan DrainTime = TimeSpan.FromSeconds(15);

    /// <summary>What one database write of an outcome, or the release, has left once the stop is set.</summary>
    public static readonly TimeSpan WriteLimit = TimeSpan.FromSeconds(5);

    /// <summary>How long the run loop waits for running passes: the drain, the writes and the release after it.</summary>
    public static readonly TimeSpan RunBudget = DrainTime + (3 * WriteLimit);

    /// <summary>How long closing the provider sessions may take after the passes ended.</summary>
    public static readonly TimeSpan SessionCloseBudget = TimeSpan.FromSeconds(10);
}
