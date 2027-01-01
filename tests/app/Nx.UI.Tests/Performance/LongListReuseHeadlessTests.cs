// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Nx.UI.Components.Controls.Lists;
using Xunit;

namespace Nx.UI.Tests.Performance;

/// <summary>
/// The long lists of contacts, groups, customers, members and dialogs build a screen of rows and give them to other
/// items.
/// </summary>
[Collection("Headless")]
public sealed class LongListReuseHeadlessTests
{
    [Theory]
    [InlineData("friends", 500)]
    [InlineData("groups", 300)]
    [InlineData("book", 500)]
    [InlineData("column", 500)]
    [InlineData("board", 500)]
    [InlineData("members", 300)]
    [InlineData("hits", 300)]
    [InlineData("candidates", 300)]
    [InlineData("share", 300)]
    public Task AList_IsScrolledToTheEndAndBack_WithFewRows(string kind, int atLeast)
        => LongListStage.ShowAsync(kind, 390, async stage =>
        {
            Assert.True(stage.List.ItemCount >= atLeast, $"{stage.List.ItemCount} items");
            HashSet<Control> trees = [];
            stage.Seen(trees);
            Assert.InRange(trees.Count, 1, 40);

            stage.Sweep(trees);
            int warm = trees.Count;
            stage.Sweep(trees);

            // Friends have a second, small kind of row: the letter above a group of them.
            Assert.InRange(trees.Count, 1, kind == "friends" ? 80 : 40);
            Assert.InRange(trees.Count - warm, 0, 2);
            Assert.True(stage.List.GetRealizedContainers().Count() <= 40);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task TheColumnOfClosedDeals_IsScrolledWithFewRows()
        => LongListStage.ShowAsync("closed", 1320, async stage =>
        {
            Assert.Equal(100, stage.List.ItemCount);
            HashSet<Control> trees = [];
            stage.Sweep(trees);

            Assert.InRange(trees.Count, 1, 40);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Theory]
    [MemberData(nameof(Departures))]
    public Task WhatLeavesTheView_IsInNoPooledRow(string kind, string how)
        => LongListStage.ShowAsync(kind, Width(kind), async stage =>
        {
            RowListBox list = stage.List;
            RowStackPanel panel = stage.Panel;
            IList items = (IList)list.ItemsSource!;
            HashSet<string> secrets = OfOneRow(list);
            Assert.NotEmpty(secrets);

            switch (how)
            {
                case "scrolled":
                    stage.Scroll.Offset = stage.Scroll.Offset.WithY(stage.Scroll.Extent.Height);
                    break;
                case "removed":
                    // Some stay, so that the rows are pooled rather than dropped with the last of them.
                    while (items.Count > 2)
                    {
                        items.RemoveAt(0);
                    }

                    break;
                default:
                    // Another account's screen takes the view.
                    stage.View.DataContext = null;
                    break;
            }

            stage.Pump();
            stage.Pump();

            Assert.All(panel.Children.Where(static c => !c.IsVisible), static row =>
            {
                Assert.Null(row.DataContext);
                Assert.DoesNotContain(row.GetVisualDescendants().OfType<Image>(), static i => i.Source is not null);
                Assert.DoesNotContain(row.GetVisualDescendants().OfType<CheckBox>(), static c => c.IsChecked == true);
            });

            // A header's letter is no one's: everything else a row said is gone from every row, shown or not.
            string[] said = [.. panel.Children.SelectMany(Words).Where(w => secrets.Contains(w))];
            Assert.Empty(said);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Theory]
    [MemberData(nameof(Kinds))]
    public Task AReusedRow_IsAsHighAsANewOne(string kind)
        => LongListStage.ShowAsync(kind, Width(kind), async stage =>
        {
            RowListBox list = stage.List;
            IList items = (IList)list.ItemsSource!;
            object[] all = [.. items.Cast<object>()];

            // The first ones, and one of each kind of row and of height.
            object[] tried = [.. all.Take(9), .. all.GroupBy(static i => i.GetType()).Select(static g => g.Last())];
            object keep = all[^1];

            double Fresh(object item)
            {
                // Emptied first: an emptied list keeps no row, so this one is new.
                items.Clear();
                stage.Pump();
                _ = items.Add(item);
                _ = items.Add(keep);
                stage.Pump();
                return list.ContainerFromIndex(0)!.Bounds.Height;
            }

            double[] fresh = [.. tried.Select(Fresh)];
            _ = Fresh(tried[0]);
            HashSet<Control> rows = [list.ContainerFromIndex(0)!];
            foreach (int i in Enumerable.Range(0, tried.Length).Concat(Enumerable.Range(0, tried.Length).Reverse()))
            {
                items[0] = tried[i];
                stage.Pump();
                Control row = list.ContainerFromIndex(0)!;
                _ = rows.Add(row);
                Assert.Same(tried[i], row.DataContext);
                Assert.Equal((i, fresh[i]), (i, row.Bounds.Height));
            }

            Assert.True(rows.Count <= 3, $"{rows.Count} rows for one place");
            await Task.CompletedTask.ConfigureAwait(true);
        });

    private static readonly string[] s_kinds = ["friends", "groups", "book", "column", "closed", "members", "hits", "candidates", "share"];

    public static TheoryData<string> Kinds => [.. s_kinds];

    public static TheoryData<string, string> Departures
    {
        get
        {
            TheoryData<string, string> data = [];
            foreach (string kind in s_kinds)
            {
                data.Add(kind, "scrolled");
                data.Add(kind, "removed");
                data.Add(kind, "account");
            }

            return data;
        }
    }

    private static int Width(string kind) => kind == "closed" ? 1320 : 390;

    // What one row on screen says and no other does: names, numbers, times.
    private static HashSet<string> OfOneRow(RowListBox list)
        => [.. list.GetRealizedContainers().SelectMany(static c => Words(c).Distinct())
            .GroupBy(static w => w).Where(static g => g.Count() == 1 && g.Key.Length > 2).Select(static g => g.Key)];

    // Everything a row says: its text, and the names a screen reader is given.
    private static IEnumerable<string> Words(Control row)
        => row.GetSelfAndVisualDescendants().OfType<Control>()
            .SelectMany(static c => new[] { (c as TextBlock)?.Text, AutomationProperties.GetName(c) })
            .Where(static w => !string.IsNullOrEmpty(w))!;
}
