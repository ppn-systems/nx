// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.Components.Behaviors;
using Nx.UI.Components.Views;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Workspace;

/// <summary>A section switch through the real views: what is on screen when, where the list stands, and how it moves.</summary>
[Collection("Headless")]
public sealed class SectionSwitchViewTests
{
    private static readonly string[] s_rows = ["hàng"];

    [Fact]
    public Task ASection_ComesBackWithItsConversationAndItsListWhereItWas()
        => RunAsync(async (window, view, vm) =>
        {
            await vm.SelectRoomAsync(SectionScene.InternalId(20)).ConfigureAwait(true);
            Pump();
            ScrollViewer scroll = ListScroll(view);
            scroll.Offset = new Vector(0, 900);
            Pump();

            await SwitchAsync(vm, WorkspaceSection.Omnichannel).ConfigureAwait(true);
            Assert.Equal(0, ListScroll(view).Offset.Y);

            await SwitchAsync(vm, WorkspaceSection.InternalChat).ConfigureAwait(true);

            Assert.Equal(900, ListScroll(view).Offset.Y);
            Assert.Equal(SectionScene.InternalId(20), vm.Room.ActiveRoomId);
        });

    // The other section's list is too short to hold the position: the rows must be there before it is set.
    [Fact]
    public Task TheListPosition_ComesBackAfterASectionWithFewConversations()
        => RunAsync(
            async (window, view, vm) =>
            {
                ListScroll(view).Offset = new Vector(0, 900);
                Pump();

                await SwitchAsync(vm, WorkspaceSection.Omnichannel).ConfigureAwait(true);
                Task switching = vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat);

                // Before anything else runs, so that the first frame has it.
                Assert.Equal(900, ListScroll(view).Offset.Y);

                Pump();
                await switching.ConfigureAwait(true);
                Assert.Equal(900, ListScroll(view).Offset.Y);
            },
            customerRooms: 2);

    [Fact]
    public Task TheList_IsOnScreenBeforeTheConversation_AndNoMessageOfTheOneLeft()
        => RunAsync(async (window, view, vm) =>
        {
            MessageListView messages = view.GetVisualDescendants().OfType<MessageListView>().Single();
            Assert.True(messages.IsEffectivelyVisible);

            Task switching = vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel);

            Assert.False(switching.IsCompleted);
            Assert.Equal(Guid.Empty, vm.Room.ActiveRoomId);
            Assert.False(messages.IsEffectivelyVisible);
            Assert.Equal(SectionScene.CustomerId(0), vm.ConversationList.SelectedConversation?.RoomId);

            Pump();
            await switching.ConfigureAwait(true);

            Assert.Equal(SectionScene.CustomerId(0), vm.Room.ActiveRoomId);
            Assert.True(messages.IsEffectivelyVisible);
        });

    [Fact]
    public Task TheContentOfListAndConversation_MovesInAtASwitch_AndAgainWhenTheConversationComes()
        => RunAsync(async (window, view, vm) =>
        {
            ConversationListView list = view.GetVisualDescendants().OfType<ConversationListView>().First();
            ConversationTimelineView timeline = view.GetVisualDescendants().OfType<ConversationTimelineView>().First();
            TaskCompletionSource frame = new();
            vm.Navigation.NextFrame = () => frame.Task;

            Task switching = vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel);

            Assert.Equal(0.4, list.Opacity);
            Assert.Equal(8, list.RenderTransform!.Value.M31);
            Assert.Equal(0.4, timeline.Opacity);
            Pump();
            Assert.Equal(TimeSpan.FromMilliseconds(120), Assert.IsType<DoubleTransition>(list.Transitions![0]).Duration);
            await SettleAsync(list, timeline).ConfigureAwait(true);

            frame.SetResult();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.Loaded);

            // The conversation alone moves again: the list was there already.
            Assert.Equal(0.4, timeline.Opacity);
            Assert.Equal(1.0, list.Opacity);
            await SettleAsync(timeline).ConfigureAwait(true);
            await switching.ConfigureAwait(true);
        });

    [Fact]
    public Task RowsButtonsDialogsAndFlyouts_MoveAsTheThemeSays()
        => RunAsync((window, view, vm) =>
        {
            Button button = new() { Content = "nút" };
            ListBox rows = new() { ItemsSource = s_rows };
            Border dialog = new() { IsVisible = false, Width = 10, Height = 10 };
            DialogBehavior.SetIsDialog(dialog, true);
            window.Content = new StackPanel { Children = { button, rows, dialog } };
            Pump();

            Assert.Equal(TimeSpan.FromMilliseconds(100), HoverDuration(button));
            Assert.Equal(TimeSpan.FromMilliseconds(100), HoverDuration(rows.GetVisualDescendants().OfType<ListBoxItem>().Single()));

            // Each time it is shown, a dialog starts unseen.
            for (int i = 0; i < 2; i++)
            {
                dialog.IsVisible = true;
                Frame(window);
                Assert.True(dialog.Opacity < 1);
                Pump(TimeSpan.FromMilliseconds(400));
                dialog.IsVisible = false;
                Pump();
            }

            Flyout flyout = new() { Content = new TextBlock { Text = "tuỳ chọn" } };
            flyout.ShowAt(button);
            Frame(window);
            FlyoutPresenter presenter = window.GetVisualDescendants().OfType<FlyoutPresenter>()
                .Concat(TopLevel.GetTopLevel((Control)flyout.Content)!.GetVisualDescendants().OfType<FlyoutPresenter>()).First();
            Assert.True(presenter.Opacity < 1);
            flyout.Hide();
            return Task.CompletedTask;
        });

    // Layout and the work posted for it, with no tick of the clock: a fade that has started is still at its start.
    private static void Frame(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    // Until what moves has arrived, however long the machine takes.
    private static async Task SettleAsync(params Control[] moving)
    {
        using CancellationTokenSource limit = new(TimeSpan.FromSeconds(30));
        while (moving.Any(static control => control.Opacity < 1))
        {
            await Task.Delay(20, limit.Token).ConfigureAwait(true);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static TimeSpan HoverDuration(Control control)
    {
        ContentPresenter presenter = control.GetVisualDescendants().OfType<ContentPresenter>().First(static p => p.Name == "PART_ContentPresenter");
        return Assert.IsType<BrushTransition>(presenter.Transitions![0]).Duration;
    }

    private static ScrollViewer ListScroll(AppShellView view)
        => view.GetVisualDescendants().OfType<ConversationListView>().First()
            .GetVisualDescendants().OfType<ListBox>().First()
            .GetVisualDescendants().OfType<ScrollViewer>().First();

    private static async Task SwitchAsync(WorkspaceViewModel vm, WorkspaceSection section)
    {
        Task switching = vm.SwitchSectionCommand.ExecuteAsync(section);
        Pump();
        await switching.ConfigureAwait(true);
        Pump();
    }

    private static void Pump(TimeSpan wait = default)
    {
        if (wait > TimeSpan.Zero)
        {
            Thread.Sleep(wait);
        }

        for (int i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static async Task RunAsync(Func<Window, AppShellView, WorkspaceViewModel, Task> test, int customerRooms = 40)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                SectionScene scene = new(40, customerRooms, 30, new SynchronousUIDispatcher());
                AppShellViewModel shell = ShowcaseShellFactory.Create(new SynchronousUIDispatcher(), startInWorkspace: false);
                await using (scene.ConfigureAwait(true))
                await using (shell.ConfigureAwait(true))
                {
                    await shell.AttachSessionAsync(scene.Session).ConfigureAwait(true);
                    AppShellView view = new() { DataContext = shell };
                    Window window = HeadlessWindows.Track(new Window { Width = 1320, Height = 840 });
                    window.Styles.Add(new StyleInclude(new Uri("avares://Nx.UI.Components/")) { Source = new Uri("avares://Nx.UI.Components/Themes/ControlStyles.axaml") });
                    window.Content = view;
                    window.Show();
                    Pump();
                    try
                    {
                        await test(window, view, shell.ActiveWorkspace!).ConfigureAwait(true);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(false);
}
