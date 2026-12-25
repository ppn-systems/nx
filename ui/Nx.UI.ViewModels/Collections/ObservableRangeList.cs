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
    private const int FewItems = 8;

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

    /// <summary>
    /// Makes the list equal to <paramref name="target"/> in place. An item whose key stays in its position is replaced,
    /// runs of new or gone keys are inserted or removed as one range each, and identical instances raise nothing.
    /// </summary>
    /// <param name="target">Desired final contents, in order.</param>
    /// <param name="keyOf">Slot identity of an item; keys should be unique, a repeated one only costs extra notifications.</param>
    [SuppressMessage("Performance", "CA1859:Use concrete types when possible for improved performance", Justification = "Public API takes the abstraction; callers pass different list types.")]
    public void UpdateTo(IReadOnlyList<T> target, Func<T, object> keyOf)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(keyOf);
        this.CheckReentrancy();

        HashSet<object> wanted = [];
        for (int i = 0; i < target.Count; i++)
        {
            _ = wanted.Add(keyOf(target[i]));
        }

        HashSet<object> held = [];
        for (int i = 0; i < this.Count; i++)
        {
            _ = held.Add(keyOf(this[i]));
        }

        int index = 0;
        while (index < target.Count)
        {
            object key = keyOf(target[index]);
            if (index < this.Count && keyOf(this[index]).Equals(key))
            {
                if (!ReferenceEquals(this[index], target[index]))
                {
                    this[index] = target[index];
                }

                index++;
            }
            else if (index < this.Count && !wanted.Contains(keyOf(this[index])))
            {
                int end = index + 1;
                while (end < this.Count && !wanted.Contains(keyOf(this[end])))
                {
                    end++;
                }

                this.RemoveRange(index, end - index);
            }
            else if (index >= this.Count || !held.Contains(key))
            {
                int end = index + 1;
                while (end < target.Count && !held.Contains(keyOf(target[end])))
                {
                    end++;
                }

                this.InsertRange(index, target, end - index);
                index = end;
            }
            else
            {
                // The item moved: take it out here, it is inserted where the target has it.
                _ = held.Remove(keyOf(this[index]));
                this.RemoveAt(index);
            }
        }

        if (this.Count > target.Count)
        {
            this.RemoveRange(target.Count, this.Count - target.Count);
        }
    }

    /// <summary>
    /// <see cref="SynchronizeTo"/> while the list and <paramref name="target"/> have at least half of the longer one in
    /// common, or both are short; otherwise one <see cref="NotifyCollectionChangedAction.Reset"/>.
    /// </summary>
    /// <returns><see langword="true"/> when the list was replaced.</returns>
    [SuppressMessage("Performance", "CA1859:Use concrete types when possible for improved performance", Justification = "Public API takes the abstraction; callers pass different list types.")]
    public bool SynchronizeOrReplaceTo(IReadOnlyList<T> target)
    {
        ArgumentNullException.ThrowIfNull(target);

        int longer = Math.Max(this.Count, target.Count);
        if (longer > FewItems)
        {
            HashSet<T> wanted = [.. target];
            int common = 0;
            for (int i = 0; i < this.Count; i++)
            {
                if (wanted.Contains(this[i]))
                {
                    common++;
                }
            }

            if (common * 2 < longer)
            {
                this.ReplaceAll(target);
                return true;
            }
        }

        this.SynchronizeTo(target);
        return false;
    }

    private void InsertRange(int index, IReadOnlyList<T> source, int count)
    {
        List<T> added = new(count);
        for (int i = 0; i < count; i++)
        {
            added.Add(source[index + i]);
            this.Items.Insert(index + i, added[i]);
        }

        this.RaiseRange(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, added, index));
    }

    private void RemoveRange(int index, int count)
    {
        List<T> removed = new(count);
        for (int i = 0; i < count; i++)
        {
            removed.Add(this.Items[index]);
            this.Items.RemoveAt(index);
        }

        this.RaiseRange(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, removed, index));
    }

    private void RaiseRange(NotifyCollectionChangedEventArgs args)
    {
        this.OnPropertyChanged(new PropertyChangedEventArgs(nameof(this.Count)));
        this.OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        this.OnCollectionChanged(args);
    }
}
