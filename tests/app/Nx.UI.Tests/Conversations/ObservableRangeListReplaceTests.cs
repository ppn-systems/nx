// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using Nx.UI.ViewModels.Collections;
using Xunit;

namespace Nx.UI.Tests.Conversations;

public sealed class ObservableRangeListReplaceTests
{
    // A long list that shares little with the new one is replaced at once. Half or more in common, as after an ordinary
    // push, is kept in place, and so is a short list: that keeps what is selected.
    [Theory]
    [InlineData(20, 100, true)]
    [InlineData(20, 11, true)]
    [InlineData(20, 10, false)]
    [InlineData(20, 1, false)]
    [InlineData(8, 100, false)]
    [InlineData(9, 100, true)]
    public void SynchronizeOrReplaceTo_ReplacesOnlyALongListThatSharesLittle(int count, int shiftedBy, bool replaces)
    {
        ObservableRangeList<int> list = [];
        list.ReplaceAll(Enumerable.Range(0, count));
        int[] target = [.. Enumerable.Range(shiftedBy, count)];
        List<NotifyCollectionChangedAction> notices = [];
        list.CollectionChanged += (_, e) => notices.Add(e.Action);

        bool replaced = list.SynchronizeOrReplaceTo(target);

        Assert.Equal(replaces, replaced);
        Assert.Equal(target, list);
        Assert.Equal(replaces, notices is [NotifyCollectionChangedAction.Reset]);
    }
}
