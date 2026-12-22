// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace Nx.UI.ViewModels.Collections;

/// <summary>
/// Bulk-capable <see cref="ObservableCollection{T}"/> that replaces contents with a single
/// <see cref="NotifyCollectionChangedAction.Reset"/> notification instead of per-item churn.
/// </summary>
/// <typeparam name="T">Element type.</typeparam>
public sealed class ObservableRangeList<T> : ObservableCollection<T>
{
    /// <summary>Replaces all items in one batched reset notification.</summary>
    public void ReplaceAll(IEnumerable<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        this.CheckReentrancy();
        this.Items.Clear();
        foreach (T item in items)
        {
            this.Items.Add(item);
        }

        this.OnPropertyChanged(new PropertyChangedEventArgs(nameof(this.Count)));
        this.OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        this.OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>
    /// Makes the list equal to <paramref name="target"/> using the fewest <c>Remove</c>/<c>Move</c>/<c>Insert</c>
    /// notifications; elements must be distinct; equality is <see cref="EqualityComparer{T}.Default"/>.
    /// </summary>
    /// <param name="target">Desired final contents, in order.</param>
    [SuppressMessage("Performance", "CA1859:Use concrete types when possible for improved performance", Justification = "Public API takes the abstraction; callers pass different list types.")]
    public void SynchronizeTo(IReadOnlyList<T> target)
    {
        ArgumentNullException.ThrowIfNull(target);

        EqualityComparer<T> comparer = EqualityComparer<T>.Default;
        HashSet<T> wanted = new(target, comparer);
        for (int i = this.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(this[i]))
            {
                this.RemoveAt(i);
            }
        }

        for (int i = 0; i < target.Count; i++)
        {
            if (i < this.Count && comparer.Equals(this[i], target[i]))
            {
                continue;
            }

            int found = -1;
            for (int j = i + 1; j < this.Count; j++)
            {
                if (comparer.Equals(this[j], target[i]))
                {
                    found = j;
                    break;
                }
            }

            if (found >= 0)
            {
                this.Move(found, i);
            }
            else
            {
                this.Insert(i, target[i]);
            }
        }
    }
}
