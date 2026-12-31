// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;

namespace Nx.Domain.Omnichannel.Inbound;

/// <summary>The stored row with the lowest <c>seq</c> of one conversation.</summary>
/// <param name="Seq">Sequence of that row.</param>
/// <param name="CreatedAt">Provider timestamp of that row.</param>
public readonly record struct StoredEdge(long Seq, DateTimeOffset CreatedAt);

/// <summary>The decision of <see cref="InboundPlacementPolicy.Decide(DateTimeOffset, StoredEdge?)"/>.</summary>
/// <param name="Placement">Where the row goes.</param>
/// <param name="PrependedSeq">The <c>seq</c> a prepended row takes; meaningless when appended.</param>
public readonly record struct InboundPlacementDecision(InboundPlacement Placement, long PrependedSeq);

/// <summary>
/// The single rule that places an inbound provider row in the <c>seq</c> space: a row strictly older than the lowest stored row goes
/// before it, every other row is appended. Pure, no I/O.
/// </summary>
public static class InboundPlacementPolicy
{
    /// <summary>Decides where a row sent at <paramref name="sentAt"/> goes.</summary>
    /// <param name="sentAt">Provider timestamp of the row.</param>
    /// <param name="firstStored">The lowest-<c>seq</c> stored row, or <see langword="null"/> when nothing is stored.</param>
    /// <returns>The placement and, when prepended, its <c>seq</c> (<c>Math.Min(first.Seq, 0) - 1</c>).</returns>
    public static InboundPlacementDecision Decide(DateTimeOffset sentAt, StoredEdge? firstStored)
    {
        if (firstStored is { } edge && sentAt < edge.CreatedAt)
        {
            return new InboundPlacementDecision(InboundPlacement.Prepended, Math.Min(edge.Seq, 0) - 1);
        }

        return new InboundPlacementDecision(InboundPlacement.Appended, 0);
    }

    /// <summary>Gets the <c>seq</c> the row takes: <c>lastSeq + 1</c> when appended, the decided non-positive value when prepended.</summary>
    /// <param name="decision">The decision for the row.</param>
    /// <param name="lastSeq">Highest <c>seq</c> allocated in the conversation so far.</param>
    /// <returns>The <c>seq</c> to insert with.</returns>
    public static long Allocate(InboundPlacementDecision decision, long lastSeq)
        => decision.Placement == InboundPlacement.Prepended ? decision.PrependedSeq : lastSeq + 1;
}
