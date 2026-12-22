// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Nx.UI.ViewModels.Collections;
using Xunit;

namespace Nx.UI.Tests.Conversations;

public sealed class ObservableRangeListSynchronizeTests
{
    private static ObservableRangeList<int> Create(out List<NotifyCollectionChangedEventArgs> events, params int[] items)
    {
        ObservableRangeList<int> list = new();
        foreach (int item in items)
        {
            list.Add(item);
        }

        List<NotifyCollectionChangedEventArgs> captured = [];
        list.CollectionChanged += (_, e) => captured.Add(e);
        events = captured;
        return list;
    }

    [Fact]
    public void SynchronizeTo_Identical_RaisesNoNotifications()
    {
        ObservableRangeList<int> list = Create(out List<NotifyCollectionChangedEventArgs> events, 1, 2, 3);
        list.SynchronizeTo([1, 2, 3]);
        Assert.Empty(events);
    }

    [Fact]
    public void SynchronizeTo_ItemMovedToFront_RaisesSingleMove()
    {
        ObservableRangeList<int> list = Create(out List<NotifyCollectionChangedEventArgs> events, 1, 2, 3);
        list.SynchronizeTo([3, 1, 2]);
        NotifyCollectionChangedEventArgs only = Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Move, only.Action);
        Assert.Equal(2, only.OldStartingIndex);
        Assert.Equal(0, only.NewStartingIndex);
        Assert.Equal([3, 1, 2], [.. list]);
    }

    [Fact]
    public void SynchronizeTo_ItemRemoved_RaisesSingleRemove()
    {
        ObservableRangeList<int> list = Create(out List<NotifyCollectionChangedEventArgs> events, 1, 2, 3);
        list.SynchronizeTo([1, 3]);
        NotifyCollectionChangedEventArgs only = Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Remove, only.Action);
        Assert.Equal([1, 3], [.. list]);
    }

    [Fact]
    public void SynchronizeTo_ItemAdded_RaisesSingleAdd()
    {
        ObservableRangeList<int> list = Create(out List<NotifyCollectionChangedEventArgs> events, 1, 3);
        list.SynchronizeTo([1, 2, 3]);
        NotifyCollectionChangedEventArgs only = Assert.Single(events);
        Assert.Equal(NotifyCollectionChangedAction.Add, only.Action);
        Assert.Equal([1, 2, 3], [.. list]);
    }

    [Fact]
    public void SynchronizeTo_NeverRaisesReset()
    {
        ObservableRangeList<int> list = Create(out List<NotifyCollectionChangedEventArgs> events, 1, 2, 3, 4);
        list.SynchronizeTo([4, 9, 2]);
        Assert.DoesNotContain(events, e => e.Action == NotifyCollectionChangedAction.Reset);
        Assert.Equal([4, 9, 2], [.. list]);
    }

    [Fact]
    public void SynchronizeTo_RandomPermutationsAndSubsets_ConvergeToTarget()
    {
        Random random = new(238);
        ObservableRangeList<int> list = Create(out List<NotifyCollectionChangedEventArgs> events);
        for (int iteration = 0; iteration < 200; iteration++)
        {
            List<int> target = [.. Enumerable.Range(0, 30).Where(_ => random.Next(3) != 0)];
            for (int i = target.Count - 1; i > 0; i--)
            {
                int j = random.Next(i + 1);
                (target[i], target[j]) = (target[j], target[i]);
            }

            list.SynchronizeTo(target);
            Assert.Equal(target, [.. list]);
        }

        Assert.DoesNotContain(events, e => e.Action == NotifyCollectionChangedAction.Reset);
    }
}
