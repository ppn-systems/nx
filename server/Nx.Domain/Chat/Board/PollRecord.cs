// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Domain.Chat.Board;

/// <summary>
/// The state of one poll. It carries no other member's id: the anonymous rule then has one place, the voter list.
/// </summary>
public sealed record PollRecord
{
    /// <summary>Option texts in the order they were written.</summary>
    public required IReadOnlyList<string> Options { get; init; }

    /// <summary>Votes per option, in the order of <see cref="Options"/>.</summary>
    public required IReadOnlyList<int> Counts { get; init; }

    /// <summary>Members who voted.</summary>
    public int VoterCount { get; init; }

    /// <summary>Whether a member may pick more than one option.</summary>
    public bool Multiple { get; init; }

    /// <summary>Whether nobody can see who voted.</summary>
    public bool Anonymous { get; init; }

    /// <summary>UTC end time, or <see langword="null"/>.</summary>
    public DateTimeOffset? ClosesAt { get; init; }

    /// <summary>UTC time somebody closed it, or <see langword="null"/>.</summary>
    public DateTimeOffset? ClosedAt { get; init; }

    /// <summary>Raised by every committed change of a vote and by closing.</summary>
    public long Version { get; init; }

    /// <summary>The viewer's choice, one bit per option.</summary>
    public int ViewerMask { get; init; }

    /// <summary>Whether <see cref="ViewerMask"/> was read for a viewer.</summary>
    public bool HasViewerMask { get; init; }
}
