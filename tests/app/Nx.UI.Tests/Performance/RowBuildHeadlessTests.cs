// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Nx.UI.Components.Controls;
using Xunit;

namespace Nx.UI.Tests.Performance;

/// <summary>What a row of a long list does not build before it is needed.</summary>
[Collection("Headless")]
public sealed class RowBuildHeadlessTests
{
    [Theory]
    [InlineData(390, "phoneRow", "tableRow")]
    [InlineData(1320, "tableRow", "phoneRow")]
    public Task ACustomer_HasTheLayoutOfTheWidthOnly(int width, string built, string other)
        => RowCostScene.RunAsync(width, 844, async (workspace, window, _) =>
        {
            ListBox list = await RowCostScene.CustomersAsync(workspace, window).ConfigureAwait(true);

            Control[] rows = [.. list.GetRealizedContainers()];
            Assert.NotEmpty(rows);
            Assert.All(rows, row => Assert.Equal((1, 0), (Layouts(row, built), Layouts(row, other))));
        });

    [Fact]
    public Task AChangeOfWidth_ChangesTheLayout_AndKeepsTheSelectionAndThePlace()
        => RowCostScene.RunAsync(390, 844, async (workspace, window, _) =>
        {
            ListBox list = await RowCostScene.CustomersAsync(workspace, window).ConfigureAwait(true);
            ScrollViewer scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            for (int i = 0; i < 40; i++)
            {
                scroll.Offset = scroll.Offset.WithY(scroll.Offset.Y + 60);
                RowCostScene.Pump(1);
            }

            object? First() => list.GetRealizedContainers()
                .Where(row => row.TranslatePoint(new Point(0, row.Bounds.Height), scroll)?.Y > 0)
                .OrderBy(row => row.TranslatePoint(default, scroll)!.Value.Y)
                .First().DataContext;
            object? top = First();
            list.SelectedItem = top;
            RowCostScene.Pump();

            foreach ((bool compact, string built, string other) in new[] { (false, "tableRow", "phoneRow"), (true, "phoneRow", "tableRow") })
            {
                workspace.Navigation.IsCompactLayout = compact;
                RowCostScene.Pump();

                Assert.All(list.GetRealizedContainers(), row => Assert.Equal((1, 0), (Layouts(row, built), Layouts(row, other))));
                Assert.Same(top, list.SelectedItem);
                Assert.Same(top, First());
            }
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task AContactsMenu_IsBuiltAtItsFirstOpening(bool keyboard)
        => RowCostScene.RunAsync(390, 844, async (workspace, window, _) =>
        {
            ListBox list = await RowCostScene.ContactsAsync(workspace, window).ConfigureAwait(true);
            Button[] more = [.. list.GetVisualDescendants().OfType<Button>().Where(static b => b.Classes.Contains("friendMore"))];
            Assert.True(more.Length > 1);
            Assert.All(more, static button => Assert.Null(Menu(button).Child));

            Button first = more[0];
            if (keyboard)
            {
                Assert.True(first.Focus(NavigationMethod.Tab));
                window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            }
            else
            {
                Point at = first.TranslatePoint(new Point(first.Bounds.Width / 2, first.Bounds.Height / 2), window)!.Value;
                window.MouseDown(at, MouseButton.Left);
                window.MouseUp(at, MouseButton.Left);
            }

            RowCostScene.Pump();
            Assert.True(first.Flyout!.IsOpen);
            Control menu = Assert.IsType<Control>(Menu(first).Child, exactMatch: false);
            Button[] entries = [.. menu.GetVisualDescendants().OfType<Button>()];
            Assert.Equal(3, entries.Length);
            Assert.All(entries, static entry => Assert.True(entry.IsEffectivelyVisible && entry.IsEffectivelyEnabled));
            Assert.All(more.Skip(1), static button => Assert.Null(Menu(button).Child));

            // A choice closes the menu and leaves the focus on the button that opened it.
            Assert.True(entries[1].Focus(NavigationMethod.Tab));
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            RowCostScene.Pump();
            Assert.False(first.Flyout.IsOpen);
            Assert.Same(first, window.FocusManager!.GetFocusedElement());
        });

    [Fact]
    public Task ScrollingThroughTwoHundredFriends_BuildsNoMenu()
        => RowCostScene.RunAsync(390, 844, async (workspace, window, view) =>
        {
            ListBox list = await RowCostScene.ContactsAsync(workspace, window).ConfigureAwait(true);
            ScrollViewer scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            HashSet<object> seen = [];
            double before;
            do
            {
                foreach (Button more in list.GetVisualDescendants().OfType<Button>().Where(static b => b.Classes.Contains("friendMore")))
                {
                    Assert.Null(Menu(more).Child);
                    // A row that was given back holds no friend.
                    if (more.DataContext is { } friend)
                    {
                        _ = seen.Add(friend);
                    }
                }

                before = scroll.Offset.Y;
                scroll.Offset = scroll.Offset.WithY(before + 300);
                RowCostScene.Pump(1);
            }
            while (scroll.Offset.Y > before);

            Assert.Equal(200, seen.Count);
        });

    // CacheLength keeps half a screen of rows on each side: twice what is seen, where 1.5 kept four times that.
    [Theory]
    [InlineData("messages")]
    [InlineData("contacts")]
    [InlineData("customers")]
    public Task AList_HoldsLittleMoreThanItShows(string which)
        => RowCostScene.RunAsync(390, 844, async (workspace, window, view) =>
        {
            ListBox list = which switch
            {
                "messages" => await RowCostScene.MessagesAsync(workspace, view).ConfigureAwait(true),
                "contacts" => await RowCostScene.ContactsAsync(workspace, window).ConfigureAwait(true),
                _ => await RowCostScene.CustomersAsync(workspace, window).ConfigureAwait(true),
            };
            ScrollViewer scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            double step = which == "messages" ? -300 : 300;
            for (int i = 0; i < 12; i++)
            {
                scroll.Offset = scroll.Offset.WithY(scroll.Offset.Y + step);
                RowCostScene.Pump(2);
            }

            Control[] held = [.. list.GetRealizedContainers()];
            int shown = held.Count(row => row.TranslatePoint(default, scroll) is { } at && at.Y < scroll.Viewport.Height && at.Y + row.Bounds.Height > 0);
            System.Console.WriteLine($"{which}: {held.Length} held, {shown} shown");
            Assert.InRange(held.Length, shown, (int)(shown * 2.5));
        });

    private static LazyPart Menu(Button more) => Assert.IsType<LazyPart>(((Flyout)more.Flyout!).Content);

    private static int Layouts(Control row, string name)
        => row.GetVisualDescendants().OfType<Grid>().Count(grid => grid.Classes.Contains(name));
}
