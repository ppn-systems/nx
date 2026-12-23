// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.UI.ViewModels.Workspace.State;

/// <summary>
/// Sequences the held rows of a room do not cover: from <paramref name="Low"/>, everything held below it being
/// complete down to there, up to <paramref name="High"/>, where the held rows above begin.
/// </summary>
internal sealed record SeqGap(int Id, long Low, long High);

/// <summary>
/// What is known about the parts of one room's history that are held. Sequences have holes, so none of it is read
/// from the numbers of the rows: only from the ranges the server answered.
/// </summary>
internal sealed class RoomCoverage
{
    private readonly List<SeqGap> _gaps = [];
    private int _nextId;

    /// <summary>The gaps between held parts, lowest first.</summary>
    public IReadOnlyList<SeqGap> Gaps => _gaps;

    /// <summary>Nothing older than the lowest held row exists.</summary>
    public bool ReachedStart { get; set; }

    /// <summary>Rows older than the first page were brought.</summary>
    public bool Paged { get; set; }

    /// <summary>
    /// The lowest sequence any page reached. It can be below every held row, when the last pages held nothing to show:
    /// the next older page is asked below it.
    /// </summary>
    public long LowestCovered { get; private set; } = long.MaxValue;

    public bool IsInGap(long roomSeq) => _gaps.Exists(g => roomSeq >= g.Low && roomSeq < g.High);

    /// <summary>Takes in that everything from <paramref name="from"/> up to, not including, <paramref name="before"/> is held.</summary>
    public void Cover(long from, long before)
    {
        this.LowestCovered = Math.Min(this.LowestCovered, from);
        for (int i = _gaps.Count - 1; i >= 0; i--)
        {
            SeqGap gap = _gaps[i];
            if (before <= gap.Low || from >= gap.High)
            {
                continue;
            }

            _gaps.RemoveAt(i);

            // The part above keeps the id of the gap: it is the row a reader already sees.
            bool keepsAbove = before < gap.High;
            if (keepsAbove)
            {
                _gaps.Insert(i, gap with { Low = before });
            }

            if (from > gap.Low)
            {
                _gaps.Insert(i, new SeqGap(keepsAbove ? ++_nextId : gap.Id, gap.Low, from));
            }
        }
    }

    /// <summary>Records a part held below the others, from which nothing is known up to <paramref name="high"/>.</summary>
    public void Open(long low, long high) => _gaps.Insert(0, new SeqGap(++_nextId, low, high));
}
