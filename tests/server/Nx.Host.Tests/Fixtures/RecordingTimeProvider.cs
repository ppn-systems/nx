// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.Time.Testing;

namespace Nx.Host.Tests.Fixtures;

/// <summary>A fake clock that records the period of every timer created on it.</summary>
internal sealed class RecordingTimeProvider(DateTimeOffset start) : FakeTimeProvider(start)
{
    public List<TimeSpan> TimerPeriods { get; } = [];

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        this.TimerPeriods.Add(period);
        return base.CreateTimer(callback, state, dueTime, period);
    }
}
