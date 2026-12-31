// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.UI.ViewModels.Performance;

/// <summary>
/// The numbers of one measurement. It takes durations and names of a closed set only: no text, name, identifier,
/// address or time of day reaches it (D17).
/// </summary>
public sealed class PerformanceRecorder
{
    private const int ListCount = 4;

    private readonly DurationStatistics[] _lists = [new(), new(), new(), new()];

    /// <summary>The gaps of frames that no list is counted for.</summary>
    public DurationStatistics Other { get; } = new();

    /// <summary>The openings of rooms that did not wait for the server.</summary>
    public DurationStatistics Room { get; } = new();

    /// <summary>The openings of rooms that showed the placeholder.</summary>
    public DurationStatistics RoomWaited { get; } = new();

    /// <summary>The frames in which <paramref name="list"/> moved.</summary>
    public DurationStatistics List(PerformanceList list) => _lists[(int)list];

    /// <summary>
    /// Counts the gap between two frames: for each list whose bit (<c>1 &lt;&lt; list</c>) is set in
    /// <paramref name="moved"/>, and for none of them under <see cref="Other"/>. Allocates nothing.
    /// </summary>
    public void Frame(TimeSpan gap, int moved)
    {
        if (moved == 0)
        {
            this.Other.Add(gap);
            return;
        }

        for (int i = 0; i < ListCount; i++)
        {
            if ((moved & (1 << i)) != 0)
            {
                _lists[i].Add(gap);
            }
        }
    }

    /// <summary>Counts the time from the opening of a room to its messages laid out.</summary>
    public void Opened(TimeSpan time, bool waited) => (waited ? this.RoomWaited : this.Room).Add(time);

    /// <summary>Forgets everything counted.</summary>
    public void Clear()
    {
        foreach (DurationStatistics list in _lists)
        {
            list.Clear();
        }

        this.Other.Clear();
        this.Room.Clear();
        this.RoomWaited.Clear();
    }
}
