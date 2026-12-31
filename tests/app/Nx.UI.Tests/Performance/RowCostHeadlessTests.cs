// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Xunit;
using Xunit.Abstractions;

namespace Nx.UI.Tests.Performance;

/// <summary>
/// What a new row of a long list allocates while the list is scrolled, on a phone. Allocations repeat within about one
/// percent; the limits are about one and a half times what was measured (messages 743 KB, contacts 378, customers 531),
/// so that a part built for every row again fails here and nothing else does.
/// </summary>
[Collection("Headless")]
public sealed class RowCostHeadlessTests(ITestOutputHelper output)
{
    private const double Step = 60;
    private const int Block = 20;

    [Fact]
    public Task AMessageRow_StaysCheap()
        => RowCostScene.RunAsync(390, 844, async (workspace, _, view) =>
        {
            ListBox list = await RowCostScene.MessagesAsync(workspace, view).ConfigureAwait(true);
            ScrollViewer scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            this.Check("messages", list, scroll, scroll.Offset.Y, -Step, limit: 1000);
        });

    [Fact]
    public Task AContactRow_StaysCheap()
        => RowCostScene.RunAsync(390, 844, async (workspace, window, _) =>
        {
            ListBox list = await RowCostScene.ContactsAsync(workspace, window).ConfigureAwait(true);
            this.Check("contacts", list, list.GetVisualDescendants().OfType<ScrollViewer>().First(), 0, Step, limit: 450);
        });

    [Fact]
    public Task ACustomerRow_StaysCheap()
        => RowCostScene.RunAsync(390, 844, async (workspace, window, _) =>
        {
            ListBox list = await RowCostScene.CustomersAsync(workspace, window).ConfigureAwait(true);
            this.Check("customers", list, list.GetVisualDescendants().OfType<ScrollViewer>().First(), 0, Step, limit: 800);
        });

    // The median over blocks of frames of the bytes a block allocates for each row it brought in.
    private void Check(string what, ListBox list, ScrollViewer scroll, double from, double step, long limit)
    {
        HashSet<object> seen = [];
        double offset = from;
        int Frame()
        {
            offset += step;
            scroll.Offset = scroll.Offset.WithY(offset);
            RowCostScene.Pump(1);
            offset = scroll.Offset.Y;
            return list.GetRealizedContainers().Count(c => c.DataContext is { } item && seen.Add(item));
        }

        // Warm-up: what is made once for the process or the list is not the cost of a row.
        for (int i = 0; i < 30; i++)
        {
            _ = Frame();
        }

        List<long> perRow = [];
        for (int block = 0; block < 8; block++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            int rows = 0;
            for (int i = 0; i < Block; i++)
            {
                rows += Frame();
            }

            if (rows > 0)
            {
                perRow.Add((GC.GetAllocatedBytesForCurrentThread() - before) / rows);
            }
        }

        Assert.True(perRow.Count >= 6, $"{what}: only {perRow.Count} blocks brought in rows");
        perRow.Sort();
        long median = perRow[perRow.Count / 2] / 1024;
        output.WriteLine($"{what}: {median} KB per new row");
        Assert.InRange(median, 1, limit);
    }
}
