// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.UI.Core.Models;

/// <summary>
/// Other members' read positions for one room. Small rooms carry identities; large rooms are aggregate and carry
/// anonymous positions only.
/// </summary>
/// <param name="Enabled"><see langword="false"/> when the organization disabled receipts (or the state is unavailable).</param>
/// <param name="IsAggregate"><see langword="true"/> for large rooms: only <paramref name="AnonymousReadSeqs"/> is populated.</param>
/// <param name="MemberReadSeqs">Last read room sequence per other member (small rooms).</param>
/// <param name="AnonymousReadSeqs">Last read room sequences without member ids (large rooms).</param>
public sealed record RoomReadReceiptSummary(
    bool Enabled,
    bool IsAggregate,
    IReadOnlyDictionary<Guid, long> MemberReadSeqs,
    IReadOnlyList<long> AnonymousReadSeqs)
{
    /// <summary>Summary meaning "show no receipts".</summary>
    public static RoomReadReceiptSummary Disabled { get; } = new(false, false, new Dictionary<Guid, long>(), []);
}
