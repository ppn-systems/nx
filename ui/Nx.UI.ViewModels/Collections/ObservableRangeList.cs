// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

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
}
