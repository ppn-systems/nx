// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Rooms;

/// <summary>Headless end-to-end tests of the in-chat / all-chats search pane.</summary>
[Collection("Headless")]
public sealed class HeadlessChatSearchFlowTests
{
    [Fact]
    public async Task SearchPane_TypeUnaccentedQuery_ShowsAccentedHit_AndClickJumpsAndHighlights()
    {
        await RunAsync(async (vm, view, showcase, time) =>
        {
            Guid roomId = vm.Room.ActiveRoomId;
            _ = showcase.SimulateIncomingMessage(roomId, "An", "Đặng Quốc Việt đã gửi báo cáo tuần");
            _ = time;
            Pump();

            TextBox box = view.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "InChatSearchBox");
            box.Text = "dang quoc viet";
            Pump();
            Assert.Equal("dang quoc viet", vm.MessageTimeline.InChatSearch.Query);

            await vm.MessageTimeline.InChatSearch.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();

            List<Button> hits = HitButtons(view);
            _ = Assert.Single(vm.MessageTimeline.InChatSearch.Results);
            _ = Assert.Single(hits);
            RoomSearchHitViewModel hit = Assert.IsType<RoomSearchHitViewModel>(hits[0].DataContext);
            Assert.Contains("Đặng", hit.Snippet, StringComparison.Ordinal);

            int scrolled = 0;
            vm.MessageTimeline.ScrollToEntryRequested += _ => scrolled++;
            hits[0].Command!.Execute(null);
            Pump();

            Assert.True(scrolled >= 1);
            MessageEntryViewModel target = vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().First(m => m.MessageId == hit.MessageId);
            Assert.True(target.IsHighlighted);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task SearchPane_HasNoScopeSelector_AndOnlyReturnsActiveRoomHits()
    {
        await RunAsync(async (vm, view, showcase, time) =>
        {
            IReadOnlyList<ConversationRoomItem> rooms = await showcase.LoadRoomsAsync().ConfigureAwait(true);
            ConversationRoomItem other = rooms.First(r => r.RoomId != vm.Room.ActiveRoomId);
            _ = showcase.SimulateIncomingMessage(other.RoomId, "Bình", "Lịch họp phòng Đào tạo ngày mai");
            _ = showcase.SimulateIncomingMessage(vm.Room.ActiveRoomId, "An", "Nhắc lịch đào tạo nội bộ");
            time.Advance(TimeSpan.FromSeconds(1));
            Pump();

            Assert.Empty(view.GetVisualDescendants().OfType<RadioButton>());

            vm.MessageTimeline.InChatSearch.Query = "dao tao";
            await vm.MessageTimeline.InChatSearch.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();

            List<RoomSearchHitViewModel> shown = [.. HitButtons(view).Select(b => b.DataContext).OfType<RoomSearchHitViewModel>()];
            Assert.NotEmpty(shown);
            Assert.All(shown, h => Assert.Equal(vm.Room.ActiveRoomId, h.RoomId));
            Assert.DoesNotContain(shown, h => h.RoomId == other.RoomId);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task SearchPane_LoadMore_AppendsNextPage_AndHidesButtonWhenShortPage()
    {
        await RunAsync(async (vm, view, showcase, time) =>
        {
            Guid roomId = vm.Room.ActiveRoomId;
            for (int i = 0; i < RoomInChatSearchViewModel.PageSize + 1; i++)
            {
                time.Advance(TimeSpan.FromSeconds(1));
                _ = showcase.SimulateIncomingMessage(roomId, "An", $"báo cáo số {i}");
            }

            vm.MessageTimeline.InChatSearch.Query = "bao cao";
            await vm.MessageTimeline.InChatSearch.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();

            Assert.Equal(RoomInChatSearchViewModel.PageSize, vm.MessageTimeline.InChatSearch.Results.Count);
            Assert.True(vm.MessageTimeline.InChatSearch.CanLoadMore);

            await vm.MessageTimeline.InChatSearch.LoadMoreCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();

            Assert.True(vm.MessageTimeline.InChatSearch.Results.Count >= RoomInChatSearchViewModel.PageSize + 1);
            Assert.Equal(vm.MessageTimeline.InChatSearch.Results.Count, vm.MessageTimeline.InChatSearch.Results.Select(r => r.MessageId).Distinct().Count());
            Assert.False(vm.MessageTimeline.InChatSearch.CanLoadMore);
            Assert.Equal(vm.MessageTimeline.InChatSearch.Results.Count, HitButtons(view).Count);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task SearchPane_NoResults_ShowsLocalizedEmptyState()
    {
        await RunAsync(async (vm, view, showcase, time) =>
        {
            _ = showcase;
            _ = time;
            vm.MessageTimeline.InChatSearch.Query = "khongcotukhoanay";
            await vm.MessageTimeline.InChatSearch.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();

            Assert.True(vm.MessageTimeline.InChatSearch.HasNoResults);
            Assert.Empty(HitButtons(view));
            Assert.Contains(
                view.GetVisualDescendants().OfType<TextBlock>(),
                t => t.IsVisible && t.Text == vm.L.SearchNoResults);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task SearchPane_StaleResponse_DoesNotOverwriteNewerSearch()
    {
        await RunAsync(async (vm, view, showcase, time) =>
        {
            Guid roomId = vm.Room.ActiveRoomId;
            _ = showcase.SimulateIncomingMessage(roomId, "An", "báo cáo doanh thu");
            time.Advance(TimeSpan.FromSeconds(1));
            _ = showcase.SimulateIncomingMessage(roomId, "An", "lịch nghỉ lễ");

            vm.MessageTimeline.InChatSearch.Query = "bao cao";
            Task first = vm.MessageTimeline.InChatSearch.ExecuteCommand.ExecuteAsync(null);
            vm.MessageTimeline.InChatSearch.Query = "nghi le";
            Task second = vm.MessageTimeline.InChatSearch.ExecuteCommand.ExecuteAsync(null);
            await Task.WhenAll(first, second).ConfigureAwait(true);
            Pump();

            List<RoomSearchHitViewModel> shown = [.. HitButtons(view).Select(b => b.DataContext).OfType<RoomSearchHitViewModel>()];
            _ = Assert.Single(shown);
            Assert.Contains("nghỉ lễ", shown[0].Snippet, StringComparison.Ordinal);
        }).ConfigureAwait(true);
    }

    private static List<Button> HitButtons(ConversationDetailsView view)
        => [.. view.GetVisualDescendants().OfType<Button>().Where(b => b.DataContext is RoomSearchHitViewModel)];

    private static void Pump()
    {
        for (int i = 0; i < 12; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static async Task RunAsync(Func<WorkspaceViewModel, ConversationDetailsView, ShowcaseWorkspaceSession, FakeTimeProvider, Task> body)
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
                        await vm.InitializeAsync().ConfigureAwait(true);
                        if (vm.Room.ActiveRoomId == Guid.Empty)
                        {
                            IReadOnlyList<ConversationRoomItem> rooms = await showcase.LoadRoomsAsync().ConfigureAwait(true);
                            await vm.SelectRoomAsync(rooms[0].RoomId).ConfigureAwait(true);
                        }

                        vm.Room.DetailsDrawer.OpenSearchInChatCommand.Execute(null);
                        ConversationDetailsView view = new() { DataContext = vm };
                        Window window = HeadlessWindows.Track(new Window { Width = 420, Height = 800, Content = view });
                        window.Show();
                        try
                        {
                            Pump();
                            await body(vm, view, showcase, time).ConfigureAwait(true);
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
