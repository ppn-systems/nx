// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views;
using Nx.UI.Components.Views.Details;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Xunit;

namespace Nx.UI.Tests.Rooms;

/// <summary>The filters of search in chat, through the real details pane.</summary>
[Collection("Headless")]
public sealed class HeadlessChatSearchFilterTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Filters_ExistAndAct_InTheWideAndTheCompactLayout(bool compact)
    {
        await RunAsync(compact, async (vm, view, showcase) =>
        {
            SearchInChatPaneView pane = view.GetVisualDescendants().OfType<SearchInChatPaneView>().Single();
            SharedMediaFilterBar bar = pane.GetVisualDescendants().OfType<SharedMediaFilterBar>().Single();
            Button sender = Named<Button>(bar, "MediaStorageSenderFilter");
            ComboBox time = Named<ComboBox>(bar, "MediaStorageTimeFilter");
            Assert.True(sender.IsEffectivelyVisible);
            Assert.True(time.IsEffectivelyVisible);
            Assert.False(Named<TextBox>(bar, "MediaStorageSearchBox").IsEffectivelyVisible);
            Assert.True(time.Bounds.Right <= bar.Bounds.Width);

            // Opening the list reads the members of the open room.
            sender.Flyout!.ShowAt(sender);
            Pump();
            IReadOnlyList<ConversationMemberItem> members = await showcase.LoadMembersAsync(vm.Room.ActiveRoomId).ConfigureAwait(true);
            Guid selfId = showcase.Account.MemberId;
            Assert.Equal(
                members.Where(m => m.MemberId != selfId).Select(m => m.MemberId).Append(selfId).Order(),
                vm.MessageTimeline.InChatSearch.Filters.SenderOptions.Where(o => o.SenderId is not null).Select(o => o.SenderId!.Value).Order());
            sender.Flyout.Hide();
            Pump();

            time.SelectedItem = vm.MessageTimeline.InChatSearch.Filters.TimeOptions.Single(o => o.Range == SharedMediaTimeRange.Custom);
            Pump();
            CalendarDatePicker from = Named<CalendarDatePicker>(bar, "MediaStorageCustomFrom");
            CalendarDatePicker to = Named<CalendarDatePicker>(bar, "MediaStorageCustomTo");
            Assert.True(from.IsEffectivelyVisible);
            Assert.True(to.IsEffectivelyVisible);
            from.SelectedDate = new DateTime(2020, 1, 1);
            to.SelectedDate = new DateTime(2020, 1, 2);
            Pump();
            TextBlock hint = Named<TextBlock>(pane, "InChatSearchHint");
            Assert.Equal(vm.L.SearchByFiltersHint, hint.Text);

            TextBox box = Named<TextBox>(pane, "InChatSearchBox");
            _ = box.Focus();
            ((Window)TopLevel.GetTopLevel(box)!).KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Pump();
            Assert.True(vm.MessageTimeline.InChatSearch.HasNoResults);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task FileOnlyHit_ShowsItsName()
    {
        await RunAsync(false, async (vm, view, showcase) =>
        {
            _ = await showcase.SendAttachmentMessageAsync(
                vm.Room.ActiveRoomId,
                Guid.CreateVersion7(),
                new PickedMediaFile { FileName = "so-do.png", ContentType = "image/png", Data = [1, 2, 3] },
                string.Empty,
                null).ConfigureAwait(true);
            vm.MessageTimeline.InChatSearch.Query = "so-do";

            await vm.MessageTimeline.InChatSearch.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();

            Button hit = view.GetVisualDescendants().OfType<Button>().First(b => b.DataContext is Nx.UI.ViewModels.Workspace.Rooms.RoomSearchHitViewModel);
            Assert.Contains(hit.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == "so-do.png");
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task ChangingRoom_ClearsTheFiltersAndTheMembers()
    {
        await RunAsync(false, async (vm, view, showcase) =>
        {
            vm.MessageTimeline.InChatSearch.RefreshSenders();
            SharedMediaTabViewModel filters = vm.MessageTimeline.InChatSearch.Filters;
            filters.SelectedSender = filters.SenderOptions[1];
            IReadOnlyList<ConversationRoomItem> rooms = await showcase.LoadRoomsAsync().ConfigureAwait(true);
            ConversationRoomItem other = rooms.First(r => r.Section == WorkspaceSection.InternalChat && r.RoomId != vm.Room.ActiveRoomId);

            // Read as the chosen room shows, before anything of it has loaded.
            List<int> offered = [];
            vm.Room.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(vm.Room.ActiveRoomId))
                {
                    offered.Add(filters.SenderOptions.Count);
                    vm.MessageTimeline.InChatSearch.RefreshSenders();
                    offered.Add(filters.SenderOptions.Count);
                }
            };

            await vm.SelectRoomAsync(other.RoomId).ConfigureAwait(true);
            Pump();

            // All alone, then all and me: nobody of the room that was left.
            Assert.Equal([1, 2], offered);
            Assert.False(filters.IsFiltered);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task CustomerConversation_HasNoSearchButton_AndNothingOpensThePane()
    {
        await RunAsync(false, async (vm, view, showcase) =>
        {
            Assert.True(vm.Room.DetailsDrawer.IsSearchInChat);
            IReadOnlyList<ConversationRoomItem> rooms = await showcase.LoadRoomsAsync().ConfigureAwait(true);
            ConversationRoomItem customer = rooms.First(r => r.Section == WorkspaceSection.Omnichannel);
            int changes = 0;
            vm.Room.DetailsDrawer.OpenSearchInChatCommand.CanExecuteChanged += (_, _) => changes++;

            List<bool> open = [];
            vm.Room.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(vm.Room.IsOmnichannelRoom))
                {
                    open.Add(vm.Room.DetailsDrawer.IsSearchInChat);
                }
            };

            await vm.SelectRoomAsync(customer.RoomId).ConfigureAwait(true);
            Pump();

            Assert.Equal([false], open);
            Assert.True(changes > 0);
            Assert.False(vm.Room.DetailsDrawer.OpenSearchInChatCommand.CanExecute(null));
            Assert.False(vm.Room.DetailsDrawer.IsSearchInChat);
            OmnichannelQuickActionsView actions = view.GetVisualDescendants().OfType<OmnichannelQuickActionsView>().Single();
            Assert.DoesNotContain(
                actions.GetVisualDescendants().OfType<Button>(),
                b => ReferenceEquals(b.Command, vm.Room.DetailsDrawer.OpenSearchInChatCommand));
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Header_HasASearchButtonForAnInternalRoomOnly_WithoutAGap(bool compact)
    {
        await RunAsync(compact, async (vm, pane, showcase) =>
        {
            TimelineHeaderView header = new() { DataContext = vm };
            Window window = HeadlessWindows.Track(new Window { Width = compact ? 360 : 900, Height = 120, Content = header });
            window.Show();
            try
            {
                Pump();
                Button[] search = [.. header.GetVisualDescendants().OfType<Button>().Where(b => ReferenceEquals(b.Command, vm.Room.DetailsDrawer.OpenSearchInChatCommand))];
                Assert.Equal(2, search.Length);
                _ = Assert.Single(search, b => b.IsEffectivelyVisible);

                IReadOnlyList<ConversationRoomItem> rooms = await showcase.LoadRoomsAsync().ConfigureAwait(true);
                await vm.SelectRoomAsync(rooms.First(r => r.Section == WorkspaceSection.Omnichannel).RoomId).ConfigureAwait(true);
                Pump();

                // Hidden, not disabled: an invisible child takes no room and no spacing in the row.
                Assert.DoesNotContain(search, b => b.IsVisible);
            }
            finally
            {
                window.Close();
            }
        }).ConfigureAwait(true);
    }

    private static T Named<T>(Control root, string name)
        where T : Control
        => root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static void Pump()
    {
        for (int i = 0; i < 12; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static async Task RunAsync(bool compact, Func<WorkspaceViewModel, ConversationDetailsView, ShowcaseWorkspaceSession, Task> body)
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;
        _ = await session.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
                ShowcaseWorkspaceSession showcase = new(time);
                await using (showcase.ConfigureAwait(true))
                {
                    WorkspaceViewModel vm = new(showcase, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), time);
                    await using (vm.ConfigureAwait(true))
                    {
                        vm.SetCompactLayout(compact);
                        await vm.InitializeAsync().ConfigureAwait(true);
                        IReadOnlyList<ConversationRoomItem> rooms = await showcase.LoadRoomsAsync().ConfigureAwait(true);
                        await vm.SelectRoomAsync(rooms.First(r => r.Section == WorkspaceSection.InternalChat && r.Kind != ConversationKind.Direct).RoomId).ConfigureAwait(true);

                        vm.Room.DetailsDrawer.OpenSearchInChatCommand.Execute(null);
                        ConversationDetailsView view = new() { DataContext = vm };
                        Window window = HeadlessWindows.Track(new Window { Width = compact ? 360 : 420, Height = 800, Content = view });
                        window.Show();
                        try
                        {
                            Pump();
                            await body(vm, view, showcase).ConfigureAwait(true);
                        }
                        finally
                        {
                            window.Close();
                        }
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }
}
