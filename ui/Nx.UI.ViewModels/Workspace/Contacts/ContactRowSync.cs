// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.UI.ViewModels.Collections;

namespace Nx.UI.ViewModels.Workspace.Contacts;

/// <summary>Brings a list of contacts or groups up to date by the rows that changed.</summary>
internal static class ContactRowSync
{
    private const int FewItems = 8;

    /// <summary>
    /// Makes <paramref name="list"/> equal to <paramref name="target"/>. The most items that already stand in the order
    /// of the target stay where they are, so that one that moved, up or down, is one removal and one insertion; an item
    /// that stays and is another object is replaced at its place. When most of a longer list changes, it is replaced.
    /// </summary>
    public static void Apply<T>(ObservableRangeList<T> list, IReadOnlyList<T> target, Func<T, object> keyOf)
    {
        Dictionary<object, int> places = new(target.Count);
        for (int i = 0; i < target.Count; i++)
        {
            places[keyOf(target[i])] = i;
        }

        HashSet<object> stay = InOrder(list, places, keyOf);
        int longer = Math.Max(list.Count, target.Count);
        if (longer > FewItems && stay.Count * 2 < longer)
        {
            list.ReplaceAll(target);
            return;
        }

        for (int i = list.Count - 1; i >= 0; i--)
        {
            if (!stay.Contains(keyOf(list[i])))
            {
                list.RemoveAt(i);
            }
        }

        for (int i = 0; i < target.Count; i++)
        {
            if (i < list.Count && keyOf(list[i]).Equals(keyOf(target[i])))
            {
                if (!ReferenceEquals(list[i], target[i]))
                {
                    list[i] = target[i];
                }
            }
            else
            {
                list.Insert(i, target[i]);
            }
        }
    }

    // The longest run, not needing to be side by side, of the listed items whose places in the target only rise.
    private static HashSet<object> InOrder<T>(ObservableRangeList<T> list, Dictionary<object, int> places, Func<T, object> keyOf)
    {
        List<(object Key, int Place, int Before)> seen = new(list.Count);

        // For each length of run, the entry of `seen` that ends the one with the lowest last place.
        List<int> ends = [];
        for (int i = 0; i < list.Count; i++)
        {
            object key = keyOf(list[i]);
            if (!places.TryGetValue(key, out int place))
            {
                continue;
            }

            int low = 0;
            int high = ends.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (seen[ends[middle]].Place < place)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }

            seen.Add((key, place, low > 0 ? ends[low - 1] : -1));
            if (low == ends.Count)
            {
                ends.Add(seen.Count - 1);
            }
            else
            {
                ends[low] = seen.Count - 1;
            }
        }

        HashSet<object> run = new(ends.Count);
        for (int i = ends.Count > 0 ? ends[^1] : -1; i >= 0; i = seen[i].Before)
        {
            _ = run.Add(seen[i].Key);
        }

        return run;
    }
}
