// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views.Details;
using Nx.UI.Core.Rooms;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Rooms;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Rooms.Search;

/// <summary>Headless end-to-end tests of the in-chat / all-chats search pane.</summary>
[Collection("Headless")]
public sealed class ChatSearchFlowHeadlessTests
{
    [Fact]
    public async Task SearchPane_TypeUnaccentedQuery_ShowsAccentedHit_AndClickJumpsAndHighlights()
    {
        await RunAsync(async (vm, view, fake, time) =>
        {
            Guid roomId = vm.Room.ActiveRoomId;
            _ = fake.SimulateIncomingMessage(roomId, "An", "Đặng Quốc Việt đã gửi báo cáo tuần");
            _ = time;
            HeadlessViews.Pump();

            TextBox box = view.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "InChatSearchBox");
            box.Text = "dang quoc viet";
            HeadlessViews.Pump();
            Assert.Equal("dang quoc viet", vm.MessageTimeline.InChatSearch.Query);

            await vm.MessageTimeline.InChatSearch.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
            HeadlessViews.Pump();

            List<Button> hits = HitButtons(view);
            _ = Assert.Single(vm.MessageTimeline.InChatSearch.Results);
            _ = Assert.Single(hits);
            RoomSearchHitViewModel hit = Assert.IsType<RoomSearchHitViewModel>(hits[0].DataContext);
            Assert.Contains("Đặng", hit.Snippet, StringComparison.Ordinal);

            int scrolled = 0;
            vm.MessageTimeline.ScrollToEntryRequested += _ => scrolled++;
            hits[0].Command!.Execute(null);
            HeadlessViews.Pump();

            Assert.True(scrolled >= 1);
            MessageEntryViewModel target = vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().First(m => m.MessageId == hit.MessageId);
            Assert.True(target.IsHighlighted);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task SearchPane_NoResults_ShowsLocalizedEmptyState()
    {
        await RunAsync(async (vm, view, fake, time) =>
        {
            _ = fake;
            _ = time;
            vm.MessageTimeline.InChatSearch.Query = "khongcotukhoanay";
            await vm.MessageTimeline.InChatSearch.ExecuteCommand.ExecuteAsync(null).ConfigureAwait(true);
            HeadlessViews.Pump();

            Assert.True(vm.MessageTimeline.InChatSearch.HasNoResults);
            Assert.Empty(HitButtons(view));
            Assert.Contains(
                view.GetVisualDescendants().OfType<TextBlock>(),
                t => t.IsVisible && t.Text == vm.L.SearchNoResults);
        }).ConfigureAwait(true);
    }

    private static List<Button> HitButtons(ConversationDetailsView view)
        => [.. view.GetVisualDescendants().OfType<Button>().Where(b => b.DataContext is RoomSearchHitViewModel)];

    private static Task RunAsync(Func<WorkspaceViewModel, ConversationDetailsView, FakeWorkspaceSession, FakeTimeProvider, Task> body)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
        return HeadlessViews.InWorkspaceAsync(time, async (vm, fake) =>
        {
            if (vm.Room.ActiveRoomId == Guid.Empty)
            {
                IReadOnlyList<ConversationRoomItem> rooms = await fake.LoadRoomsAsync().ConfigureAwait(true);
                await vm.SelectRoomAsync(rooms[0].RoomId).ConfigureAwait(true);
            }

            vm.Room.DetailsDrawer.OpenSearchInChatCommand.Execute(null);
            ConversationDetailsView view = new() { DataContext = vm };
            using (HeadlessViews.Show(view, 420, 800))
            {
                await body(vm, view, fake, time).ConfigureAwait(true);
            }
        });
    }
}
