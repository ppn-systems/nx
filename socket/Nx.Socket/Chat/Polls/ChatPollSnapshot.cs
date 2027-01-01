// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;

namespace Nx.Socket.Chat.Polls;

/// <summary>State of a poll copied out of a pooled wire packet.</summary>
/// <param name="Options">Option texts.</param>
/// <param name="Counts">Votes per option.</param>
/// <param name="VoterCount">Members who voted.</param>
/// <param name="Multiple">Whether more than one option may be picked.</param>
/// <param name="Anonymous">Whether nobody can see who voted.</param>
/// <param name="ClosesAtUnixMs">End time, or 0.</param>
/// <param name="ClosedAtUnixMs">When it was closed, or 0.</param>
/// <param name="Version">Raised with every change.</param>
/// <param name="ViewerMask">The member's choice, or <see langword="null"/> when the server did not say.</param>
public sealed record ChatPollSnapshot(
    IReadOnlyList<string> Options,
    IReadOnlyList<int> Counts,
    int VoterCount,
    bool Multiple,
    bool Anonymous,
    long ClosesAtUnixMs,
    long ClosedAtUnixMs,
    long Version,
    int? ViewerMask);
