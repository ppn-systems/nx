// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.UI.Storage.LocalStore;

/// <summary>Collapses duplicate ids so that both local stores behave identically.</summary>
internal static class LastOccurrenceWins
{
    /// <summary>
    /// Keeps each id once, as its last occurrence, ordered by the position of that last occurrence
    /// (<c>[a1, b, a2]</c> becomes <c>[b, a2]</c>).
    /// </summary>
    internal static List<T> Collapse<T>(IReadOnlyList<T> items, Func<T, Guid> key)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(key);
        HashSet<Guid> seen = [];
        List<T> result = new(items.Count);
        for (int i = items.Count - 1; i >= 0; i--)
        {
            T item = items[i];
            if (seen.Add(key(item)))
            {
                result.Add(item);
            }
        }

        result.Reverse();
        return result;
    }
}
