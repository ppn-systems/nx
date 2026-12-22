// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Satellites.Runtime.Hosting;

/// <summary>
/// The time a connector has after the stop signal. At worst the runs take <see cref="RunBudget"/> (25 s: a provider call may
/// finish for <see cref="DrainTime"/>, 15 s, then up to two outcome writes of <see cref="WriteLimit"/>, 5 s each) and closing the
/// sessions takes <see cref="SessionCloseBudget"/> (10 s): 35 s in all. <c>stop_grace_period</c> in <c>deploy/docker-compose.yml</c>
/// is 45 s, which leaves 10 s of margin. Change them together. An idle connector waits for none of this.
/// </summary>
public static class ShutdownTiming
{
    /// <summary>How long a provider call that already started may still run after the stop signal.</summary>
    public static readonly TimeSpan DrainTime = TimeSpan.FromSeconds(15);

    /// <summary>Deadline of one database write of an outcome; it never takes the stop signal.</summary>
    public static readonly TimeSpan WriteLimit = TimeSpan.FromSeconds(5);

    /// <summary>How long the run loop waits for running passes: the drain and the writes after it.</summary>
    public static readonly TimeSpan RunBudget = DrainTime + (2 * WriteLimit);

    /// <summary>How long closing the provider sessions may take after the passes ended.</summary>
    public static readonly TimeSpan SessionCloseBudget = TimeSpan.FromSeconds(10);
}
