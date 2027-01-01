// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Linq;
using Nx.UI.Core.Messages;
using Xunit;

namespace Nx.UI.Tests.Fixtures;

/// <summary>Compares reaction chips by what they hold.</summary>
internal static class ReactionChips
{
    /// <summary>
    /// The record compares <see cref="ReactionSummaryItem.ReactorIds"/> by reference, and the store gives back a list of its own.
    /// </summary>
    public static void AssertSame(IEnumerable<ReactionSummaryItem> expected, IEnumerable<ReactionSummaryItem> actual)
        => Assert.Equal(expected.Select(Value), actual.Select(Value));

    private static (string Emoji, int Count, bool ReactedByMe, string Reactors) Value(ReactionSummaryItem chip)
        => (chip.Emoji, chip.Count, chip.ReactedByMe, string.Join(',', chip.ReactorIds));
}
