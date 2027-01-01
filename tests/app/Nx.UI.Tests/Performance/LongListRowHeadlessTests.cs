// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Nx.UI.Components.Controls.Lists;
using Nx.UI.Components.Views.Customers.Pipelines;
using Nx.UI.ViewModels.Workspace.Customers;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;

namespace Nx.UI.Tests.Performance;

/// <summary>
/// What is open, chosen or held on a row of a long list stays with its item when the row is given to another one, and
/// the keyboard reaches the rows below the screen.
/// </summary>
[Collection("Headless")]
public sealed class LongListRowHeadlessTests
{
    [Theory]
    [InlineData("friends", "friendMore")]
    [InlineData("groups", "groupMore")]
    public Task TheFlyoutOfARow_ClosesWithIt_AndIsOfTheNextItemAfterwards(string kind, string button)
        => LongListStage.ShowAsync(kind, 390, async stage =>
        {
            Control row = stage.List.GetRealizedContainers().First(c => More(c, button) is not null);
            Button more = More(row, button)!;
            FlyoutBase flyout = more.Flyout!;
            flyout.ShowAt(more);
            stage.Pump();
            Assert.True(flyout.IsOpen);

            IList items = (IList)stage.List.ItemsSource!;
            items.Remove(row.DataContext);
            stage.Pump();
            Assert.False(flyout.IsOpen);

            stage.Scroll.Offset = stage.Scroll.Offset.WithY(3000);
            stage.Pump();
            Control reused = stage.List.GetRealizedContainers().First(c => More(c, button) is not null);
            Button again = More(reused, button)!;
            again.Flyout!.ShowAt(again);
            stage.Pump();
            Control content = (Control)((Flyout)again.Flyout).Content!;
            Assert.All(
                content.GetVisualDescendants().OfType<Button>(),
                b => Assert.Same(reused.DataContext, b.DataContext));
            again.Flyout.Hide();
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Theory]
    [InlineData("column", 390)]
    [InlineData("closed", 1320)]
    public Task TheMenuOfACard_ClosesWithItsRow(string kind, int width)
        => LongListStage.ShowAsync(kind, width, async stage =>
        {
            // A customer of the list has a menu when there is something to do for them.
            Control row = stage.List.GetRealizedContainers().First(static c => c.DataContext is not CustomerRowViewModel { HasActions: false });
            row.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = InputElement.ContextRequestedEvent });
            stage.Pump();
            ContextMenu menu = stage.List.FindAncestorOfType<CustomerColumnView>()?.RowMenu
                ?? stage.List.FindAncestorOfType<ClosedDealsColumnView>()!.CardMenu!;
            Assert.True(menu.IsOpen);

            ((IList)stage.List.ItemsSource!).Remove(row.DataContext);
            stage.Pump();

            Assert.False(menu.IsOpen);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Theory]
    [InlineData("friends", 390)]
    [InlineData("column", 390)]
    [InlineData("closed", 1320)]
    public Task TheChosenRow_IsNotPassedOn(string kind, int width)
        => LongListStage.ShowAsync(kind, width, async stage =>
        {
            RowListBox list = stage.List;
            object chosen = ((IList)list.ItemsSource!)[3]!;
            list.SelectedItem = chosen;
            stage.Pump();

            for (double y = 300; y < 4000; y += 300)
            {
                stage.Scroll.Offset = stage.Scroll.Offset.WithY(y);
                stage.Pump();
                Assert.All(stage.Panel.Children, c => Assert.Equal(ReferenceEquals(c.DataContext, chosen), ((ListBoxItem)c).IsSelected));
            }

            Assert.Same(chosen, list.SelectedItem);
            stage.Scroll.Offset = default;
            stage.Pump();
            Assert.True(((ListBoxItem)list.ContainerFromItem(chosen)!).IsSelected);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Theory]
    [InlineData("candidates")]
    [InlineData("share")]
    public Task ACheckedRow_IsNotPassedOn(string kind)
        => LongListStage.ShowAsync(kind, 390, async stage =>
        {
            RowListBox list = stage.List;
            CheckBox first = list.ContainerFromIndex(0)!.GetVisualDescendants().OfType<CheckBox>().First();
            first.IsChecked = true;
            stage.Pump();

            for (double y = 300; y < 4000; y += 300)
            {
                stage.Scroll.Offset = stage.Scroll.Offset.WithY(y);
                stage.Pump();
                Assert.All(
                    list.GetRealizedContainers().Where(c => list.IndexFromContainer(c) > 0),
                    static c => Assert.NotEqual(true, c.GetVisualDescendants().OfType<CheckBox>().First().IsChecked));
            }

            stage.Scroll.Offset = default;
            stage.Pump();
            Assert.True(list.ContainerFromIndex(0)!.GetVisualDescendants().OfType<CheckBox>().First().IsChecked);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task AFingerThatIsDown_ChoosesNothingOfTheNextItem()
        => LongListStage.ShowAsync("hits", 390, async stage =>
        {
            RowListBox list = stage.List;
            List<long> chosen = [];
            IList items = (IList)list.ItemsSource!;
            RoomSearchHitViewModel Hit(long seq) => new(
                System.Guid.Empty, System.Guid.Empty, seq, "Người gửi", "tìm thấy", "08:00", (_, _, at) => chosen.Add(at));
            items[1] = Hit(1);
            stage.Pump();
            Control row = list.ContainerFromIndex(1)!;
            Button button = row.GetVisualDescendants().OfType<Button>().First();
            Point at = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), stage.Window)!.Value;

            IHeadlessTouchPointer finger = stage.Window.TouchBegin(at);
            stage.Pump();
            items[1] = Hit(2);
            stage.Pump();
            Assert.Same(row, list.ContainerFromIndex(1));
            stage.Window.TouchEnd(finger, at);
            stage.Pump();

            Assert.Empty(chosen);

            // A press that finds its item still there is a click.
            stage.Window.TouchEnd(stage.Window.TouchBegin(at), at);
            stage.Pump();
            Assert.Equal([2L], chosen);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Theory]
    [InlineData("friends")]
    [InlineData("column")]
    [InlineData("members")]
    public Task ThePointer_DoesNotStayOnARowThatIsGivenBack(string kind)
        => LongListStage.ShowAsync(kind, 390, async stage =>
        {
            Control row = stage.List.GetRealizedContainers().ElementAt(2);
            Point at = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), stage.Window)!.Value;
            stage.Window.MouseMove(at);
            stage.Pump();

            for (double y = 300; y < 3000; y += 300)
            {
                stage.Scroll.Offset = stage.Scroll.Offset.WithY(y);
                stage.Pump();
            }

            Assert.All(stage.Pooled, static c =>
            {
                Assert.False(c.IsPointerOver);
                Assert.DoesNotContain(c.Classes, static name => name is ":pressed" or ":pointerover");
            });
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ACardThatIsDragged_IsNotTheNextOneOfItsRow(bool givenBack)
        => LongListStage.ShowAsync("board", 1320, async stage =>
        {
            CustomerColumnView[] columns = [.. stage.View.GetVisualDescendants().OfType<CustomerColumnView>()];
            RowListBox list = stage.List;
            CustomerColumnView from = list.FindAncestorOfType<CustomerColumnView>()!;
            CustomerColumnView other = columns.First(c => c != from && c.IsEffectivelyVisible);
            Control row = list.GetRealizedContainers().ElementAt(1);
            Point at = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), stage.Window)!.Value;
            stage.Window.MouseDown(at, MouseButton.Left);
            stage.Pump();

            if (givenBack)
            {
                ((IList)list.ItemsSource!).Remove(row.DataContext);
                stage.Pump();
            }

            Point to = other.TranslatePoint(new Point(other.Bounds.Width / 2, other.Bounds.Height / 2), stage.Window)!.Value;
            stage.Window.MouseMove(to, RawInputModifiers.LeftMouseButton);
            stage.Pump();

            Assert.Equal(!givenBack, other.FindControl<Border>("ColumnFrame")!.Classes.Contains("drop"));
            stage.Window.MouseUp(new Point(1, 1), MouseButton.Left);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Theory]
    [InlineData("groups")]
    [InlineData("members")]
    [InlineData("hits")]
    [InlineData("candidates")]
    [InlineData("share")]
    public Task Tab_GoesThroughTheRowsInTheirOrder_ToThoseBelowTheScreen_AndBack(string kind)
        => LongListStage.ShowAsync(kind, 390, async stage =>
        {
            RowListBox list = stage.List;
            int At() => IndexOfFocus(stage);
            Control first = list.ContainerFromIndex(0)!.GetVisualDescendants().OfType<Control>()
                .First(static c => c.Focusable && c.IsEffectivelyVisible && c.IsEffectivelyEnabled);
            Assert.True(first.Focus(NavigationMethod.Tab));

            List<int> forward = [0];
            while (forward[^1] < 60 && forward.Count < 400)
            {
                Press(stage, PhysicalKey.Tab, RawInputModifiers.None);
                forward.Add(At());
            }

            AssertWalk(forward, 1, kind);

            List<int> back = [forward[^1]];
            while (back[^1] > 0 && back.Count < 400)
            {
                Press(stage, PhysicalKey.Tab, RawInputModifiers.Shift);
                back.Add(At());
            }

            AssertWalk(back, -1, kind);
            Assert.Equal(0, back[^1]);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    // The controls of a dialog above and below its scroll area: focusing one scrolls nothing, so the rows next to it
    // are not built by that.
    [Theory]
    [InlineData("candidates")]
    [InlineData("share")]
    public Task TabFromOutsideTheScrollArea_EntersAtTheFirstItem_AndShiftTabAtTheLast(string kind)
        => LongListStage.ShowAsync(kind, 390, async stage =>
        {
            RowListBox list = stage.List;
            int last = list.ItemCount - 1;
            ScrollViewer scroll = stage.Scroll;
            Visual[] all = [.. stage.View.GetVisualDescendants()];
            bool Outside(Visual c) => c is InputElement { Focusable: true, IsEffectivelyVisible: true, IsEffectivelyEnabled: true }
                && c != scroll && !scroll.IsVisualAncestorOf(c);
            InputElement before = (InputElement)all.TakeWhile(c => c != scroll).Last(Outside);
            InputElement after = (InputElement)all.SkipWhile(c => c != scroll).First(Outside);

            scroll.Offset = scroll.Offset.WithY(scroll.Extent.Height);
            stage.Pump();
            Assert.Null(list.ContainerFromIndex(0));
            Assert.True(before.Focus(NavigationMethod.Tab));
            Press(stage, PhysicalKey.Tab, RawInputModifiers.None);
            Assert.Equal(0, IndexOfFocus(stage));

            Assert.True(before.Focus(NavigationMethod.Tab));
            scroll.Offset = default;
            stage.Pump();
            Assert.Null(list.ContainerFromIndex(last));
            Assert.True(after.Focus(NavigationMethod.Tab));
            Press(stage, PhysicalKey.Tab, RawInputModifiers.Shift);
            Assert.Equal(last, IndexOfFocus(stage));
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Theory]
    [InlineData("friends", 390)]
    [InlineData("column", 390)]
    [InlineData("closed", 1320)]
    public Task TheArrows_ReachTheRowsBelowTheScreen(string kind, int width)
        => LongListStage.ShowAsync(kind, width, async stage =>
        {
            RowListBox list = stage.List;
            Control start = list.GetRealizedContainers().Where(static c => c.Focusable).OrderBy(list.IndexFromContainer).First();
            Assert.True(start.Focus(NavigationMethod.Tab));

            List<int> walk = [IndexOfFocus(stage)];
            while (walk[^1] < 60 && walk.Count < 100)
            {
                Press(stage, PhysicalKey.ArrowDown, RawInputModifiers.None);
                walk.Add(IndexOfFocus(stage));
            }

            Assert.True(walk[^1] >= 60, string.Join(',', walk));
            Assert.Equal(walk.Order(), walk);
            await Task.CompletedTask.ConfigureAwait(true);
        });

    [Fact]
    public Task TheFocus_ComesBackToTheRowAfterItsMenu()
        => LongListStage.ShowAsync("groups", 390, async stage =>
        {
            Button more = More(stage.List.ContainerFromIndex(2)!, "groupMore")!;
            Assert.True(more.Focus(NavigationMethod.Tab));
            Press(stage, PhysicalKey.Enter, RawInputModifiers.None);
            Assert.True(more.Flyout!.IsOpen);

            Press(stage, PhysicalKey.Escape, RawInputModifiers.None);

            Assert.False(more.Flyout.IsOpen);
            Assert.Same(more, stage.Window.FocusManager!.GetFocusedElement());
            await Task.CompletedTask.ConfigureAwait(true);
        });

    private static Button? More(Control row, string name)
        => row.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Classes.Contains(name));

    private static void Press(LongListStage stage, PhysicalKey physical, RawInputModifiers modifiers)
    {
        stage.Window.KeyPressQwerty(physical, modifiers);
        stage.Window.KeyReleaseQwerty(physical, modifiers);
        stage.Pump();
    }

    private static int IndexOfFocus(LongListStage stage)
    {
        Control? focused = stage.Window.FocusManager.GetFocusedElement() as Control;
        Control? row = focused?.GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(c => c.GetVisualParent() == stage.Panel);
        return row is null ? -1 : stage.List.IndexFromContainer(row);
    }

    // One row after another, none skipped; a row without a thing to focus, as a joined colleague's, may be.
    private static void AssertWalk(List<int> walk, int step, string kind)
    {
        for (int i = 1; i < walk.Count; i++)
        {
            int moved = (walk[i] - walk[i - 1]) * step;
            Assert.True(moved is 0 or 1 || (kind == "candidates" && moved == 2), string.Join(',', walk));
        }
    }
}
