// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nx.UI.Components.Behaviors;
using Nx.UI.Components.Views.Conversations;
using Nx.UI.Components.Views.Details;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.Contracts.Common;
using NSubstitute;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Workspace.Layout;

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

    // The header and the details pane follow the open room: with none, they name nobody and offer nothing.
    [Theory]
    [InlineData(3)]
    [InlineData(0)]
    public Task TheCustomerConversationLeft_IsNowhereUnderTheOtherSection(int internalRooms)
        => RunAsync(
            async (window, view, vm) =>
            {
                await SwitchAsync(vm, WorkspaceSection.Omnichannel).ConfigureAwait(true);
                await ShowCustomerCardAsync(view, vm).ConfigureAwait(true);
                TaskCompletionSource frame = new();
                vm.Navigation.NextFrame = () => frame.Task;

                Task switching = vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat);
                Pump();

                AssertNothingOfACustomer(view);
                Assert.True(vm.Navigation.IsDetailsPaneOpen);

                frame.SetResult();
                await switching.ConfigureAwait(true);
                Pump();
                if (internalRooms == 0)
                {
                    AssertNothingOfACustomer(view);
                }
                else
                {
                    Assert.NotEmpty(Offered(view));
                }
            },
            internalRooms: internalRooms,
            arrange: CustomerWithACard);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ACustomerConversationTakenAwayWhileOpen_IsNowhereOnScreen(bool byThisDevice)
        => RunAsync(
            async (window, view, vm) =>
            {
                await SwitchAsync(vm, WorkspaceSection.Omnichannel).ConfigureAwait(true);
                SectionScene scene = s_scene!;
                await ShowCustomerCardAsync(view, vm).ConfigureAwait(true);
                vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
                Pump();

                _ = scene.Rooms.RemoveAll(static r => r.RoomId == SectionScene.CustomerId(0));
                scene.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(SectionScene.CustomerId(0), byThisDevice);
                // Removed by another device closes the pane; opened again, it has nothing to show either.
                vm.Navigation.IsDetailsPaneOpen = true;
                Pump();

                AssertNothingOfACustomer(view);
            },
            arrange: CustomerWithACard);

    // A list that is mostly new is replaced as a whole, and the row of the open conversation stays marked.
    [Fact]
    public Task TheOpenConversation_StaysMarkedWhenTheListIsReplaced()
        => RunAsync(async (window, view, vm) =>
        {
            await vm.SelectRoomAsync(SectionScene.InternalId(30)).ConfigureAwait(true);
            Pump();
            ListBox rows = view.GetVisualDescendants().OfType<ConversationListView>().First()
                .GetVisualDescendants().OfType<ListBox>().First();
            int picked = 0;
            vm.ConversationList.ConversationPicked += _ => picked++;

            foreach (string query in (string[])["nội bộ 3", string.Empty])
            {
                vm.ConversationList.SearchQuery = query;
                Pump();

                Assert.Equal(SectionScene.InternalId(30), Assert.IsType<ConversationListItemViewModel>(rows.SelectedItem).RoomId);
            }

            Assert.Equal(0, picked);
        });

    // A pane taken off the screen in the middle of the move comes back as it should look, not half faded.
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task APaneAwayInTheMiddleOfItsMove_ComesBackFullyShown(bool started, bool hidden)
        => RunAsync(async (window, view, vm) =>
        {
            ConversationListView list = view.GetVisualDescendants().OfType<ConversationListView>().First();
            ConversationTimelineView timeline = view.GetVisualDescendants().OfType<ConversationTimelineView>().First();
            Task switching = vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel);
            Assert.Equal(0.4, list.Opacity);
            if (started)
            {
                Pump();
            }

            if (hidden)
            {
                view.IsVisible = false;
            }
            else
            {
                window.Content = null;
            }

            Pump(TimeSpan.FromMilliseconds(400));
            view.IsVisible = true;
            window.Content = view;
            Pump();

            await SettleAsync(list, timeline).ConfigureAwait(true);
            await switching.ConfigureAwait(true);
        });

    private const string Handle = "khach-handle-rieng";

    private static void CustomerWithACard(SectionScene scene)
    {
        int at = scene.Rooms.FindIndex(static r => r.RoomId == SectionScene.CustomerId(0));
        scene.Rooms[at] = scene.Rooms[at] with
        {
            CustomerHandle = Handle,
            ContactName = "Khách quen",
            ChannelContactId = Guid.CreateVersion7(),
            AssigneeMemberIds = [Guid.CreateVersion7()],
            AssigneeName = "Người phụ trách",
        };
        _ = scene.Session.CustomerContacts.LoadCustomerPhoneAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult((OpStatus.Ok, Handle)));
    }

    private static async Task ShowCustomerCardAsync(AppShellView view, WorkspaceViewModel vm)
    {
        await vm.SelectRoomAsync(SectionScene.CustomerId(0)).ConfigureAwait(true);
        vm.Navigation.IsDetailsPaneOpen = true;
        Pump();
        Assert.NotEmpty(Offered(view));
        Assert.Contains(Written(view), static text => text.Contains(Handle, StringComparison.Ordinal));
    }

    private static void AssertNothingOfACustomer(AppShellView view)
    {
        Assert.Empty(Offered(view));
        Assert.DoesNotContain(Written(view), static text => text.Contains(Handle, StringComparison.Ordinal));
    }

    // What the header of the conversation and the details pane put on screen: their buttons and their words.
    private static List<string> Offered(AppShellView view)
        => [.. view.GetVisualDescendants()
            .Where(static v => v is TimelineHeaderView or ConversationDetailsView)
            .SelectMany(static v => v.GetVisualDescendants())
            .OfType<Control>()
            .Where(static c => c.IsEffectivelyVisible)
            .Select(static c => c switch
            {
                Button button => AutomationProperties.GetName(button) ?? button.Name ?? button.GetType().Name,
                TextBlock block => block.Text ?? block.Inlines?.Text ?? string.Empty,
                _ => string.Empty,
            })
            .Where(static text => text.Length > 0)];

    private static IEnumerable<string> Written(AppShellView view)
        => view.GetVisualDescendants().OfType<Control>()
            .Where(static c => c.IsEffectivelyVisible)
            .Select(static c => c switch
            {
                TextBlock block => block.Text ?? string.Empty,
                TextBox box => box.Text ?? string.Empty,
                _ => string.Empty,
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

    // The scene of the running test; the headless tests run one at a time.
    private static SectionScene? s_scene;

    private static async Task RunAsync(
        Func<Window, AppShellView, WorkspaceViewModel, Task> test,
        int customerRooms = 40,
        int internalRooms = 40,
        Action<SectionScene>? arrange = null)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                SectionScene scene = new(internalRooms, customerRooms, 30, new FakeSynchronousUIDispatcher());
                arrange?.Invoke(scene);
                s_scene = scene;
                AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), startInWorkspace: false);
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
