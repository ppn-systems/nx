// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Components.Views;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Workspace;

/// <summary>The oversee entry, the next page and the empty answer, seen and pressed in the conversation list.</summary>
[Collection("Headless")]
public sealed class OverseeViewHeadlessTests
{
    private const string Permission = OverseeViewModel.Permission;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Desktop_EntryInTheListHeader_OnlyWithTheRight(bool granted)
    {
        EmptyListSession list = granted ? new(Permission) : new();
        Pages(list, (false, [Overseen(1)]));

        await RunAsync(list, compact: false, async (vm, view, window) =>
        {
            Button entry = Find<Button>(view, "OverseeButton");
            Assert.Equal(granted, entry.IsEffectivelyVisible);
            if (granted)
            {
                Press(window, entry);
                Assert.Equal(["Phòng 1"], Titles(vm));
            }

            await Task.CompletedTask.ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LoadMore_IsThereWhileThereIsMore_AndPressingItAsksTheNextPage(bool compact)
    {
        EmptyListSession list = new(Permission);
        Pages(list, (true, [Overseen(1), Overseen(2)]), (false, [Overseen(3)]));

        await RunAsync(list, compact, async (vm, view, window) =>
        {
            Button more = Find<Button>(view, "OverseeLoadMoreButton");
            Assert.False(more.IsEffectivelyVisible);

            await vm.Oversee.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();
            Assert.True(more.IsEffectivelyVisible);
            Assert.Equal(vm.L.OverseeLoadMore, more.Content);
            ViewPictures.Save(window, compact ? "oversee-more-phone" : "oversee-more-desktop");

            Assert.Equal(!compact, Find<Button>(view, "OverseeButton").IsEffectivelyVisible);
            Press(window, more);
            Assert.Equal(["Phòng 1", "Phòng 2", "Phòng 3"], Titles(vm).Order());
            Assert.False(more.IsEffectivelyVisible);
            _ = list.Session.Received(1).ListOverseeRoomsAsync(Overseen(2).RoomId, 50, Arg.Any<CancellationToken>());
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task LoadMore_NotShownWhereNoOverseenRoomIsListed()
    {
        EmptyListSession list = new(Permission);
        Pages(list, (true, [Overseen(1)]));

        await RunAsync(list, compact: false, async (vm, view, _) =>
        {
            await vm.Oversee.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();
            Button more = Find<Button>(view, "OverseeLoadMoreButton");
            Assert.True(more.IsEffectivelyVisible);

            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            Pump();
            Assert.False(more.IsEffectivelyVisible);
            Assert.False(Find<Button>(view, "OverseeButton").IsEffectivelyVisible);

            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
            vm.ConversationList.FilterTabs[1].SelectCommand.Execute(null);
            Pump();
            Assert.Empty(vm.ConversationList.Conversations);
            Assert.False(more.IsEffectivelyVisible);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NothingToOversee_IsSaidUnderTheList_AndCanBeDismissed(bool compact)
    {
        EmptyListSession list = new(Permission);
        Pages(list, (false, []));

        await RunAsync(list, compact, async (vm, view, window) =>
        {
            Border strip = Find<Border>(view, "OverseeStatusStrip");
            Assert.False(strip.IsEffectivelyVisible);

            await vm.Oversee.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();
            Assert.True(strip.IsEffectivelyVisible);
            Assert.Contains(strip.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == vm.L.OverseeRoomListEmpty);
            ViewPictures.Save(window, compact ? "oversee-none-phone" : "oversee-none-desktop");

            // The search results lie over the message as over the list.
            vm.ConversationList.SearchQuery = "phòng";
            Pump();
            ScrollViewer results = Find<ScrollViewer>(view, "SidebarSearchResults");
            Assert.True(results.IsEffectivelyVisible);
            Assert.True(results.Bounds.Bottom >= strip.TranslatePoint(new Point(0, strip.Bounds.Height), (Visual)results.Parent!)!.Value.Y);
            vm.ConversationList.SearchQuery = string.Empty;

            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            Pump();
            Assert.False(strip.IsEffectivelyVisible);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
            Pump();

            Press(window, Find<Button>(view, "DismissOverseeStatusButton"));
            Assert.False(strip.IsEffectivelyVisible);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task ReloadedRoomList_HasNoNextPage_AndDropsOneStillOnItsWay()
    {
        EmptyListSession list = new(Permission);
        TaskCompletionSource<(OpStatus, bool, IReadOnlyList<ConversationRoomItem>)> late = new();
        _ = list.Session.ListOverseeRoomsAsync(Guid.Empty, 50, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, bool, IReadOnlyList<ConversationRoomItem>)>((OpStatus.Ok, true, [Overseen(1)])));
        _ = list.Session.ListOverseeRoomsAsync(Overseen(1).RoomId, 50, Arg.Any<CancellationToken>()).Returns(late.Task);

        await RunAsync(list, compact: false, async (vm, view, _) =>
        {
            await vm.Oversee.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();
            Button more = Find<Button>(view, "OverseeLoadMoreButton");
            Assert.True(more.IsEffectivelyVisible);
            Task next = vm.Oversee.LoadMoreCommand.ExecuteAsync(null);

            list.Connect(WorkspaceConnectionState.Reconnecting);
            list.Connect(WorkspaceConnectionState.Connected);
            Pump();
            Assert.Empty(Titles(vm));
            Assert.False(vm.Oversee.HasMore);

            late.SetResult((OpStatus.Ok, true, [Overseen(2)]));
            await next.ConfigureAwait(true);
            Pump();
            Assert.Empty(Titles(vm));
            Assert.Empty(vm.Oversee.Rooms);
            Assert.False(more.IsEffectivelyVisible);
        }).ConfigureAwait(true);
    }

    private static ConversationRoomItem Overseen(int id)
        => EmptyListSession.Chat($"Phòng {id}", id) with { IsOverseeReadOnly = true };

    private static void Pages(EmptyListSession list, params (bool HasMore, ConversationRoomItem[] Rooms)[] pages)
    {
        Guid after = Guid.Empty;
        foreach ((bool hasMore, ConversationRoomItem[] rooms) in pages)
        {
            _ = list.Session.ListOverseeRoomsAsync(after, 50, Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<(OpStatus, bool, IReadOnlyList<ConversationRoomItem>)>((OpStatus.Ok, hasMore, rooms)));
            after = rooms.Length > 0 ? rooms[^1].RoomId : after;
        }
    }

    private static IEnumerable<string> Titles(WorkspaceViewModel vm) => vm.ConversationList.Conversations.Select(c => c.Title);

    private static T Find<T>(Visual view, string name)
        where T : Control
        => view.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static void Press(Window window, Control control)
    {
        Point centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        Pump();
    }

    private static void Pump()
    {
        for (int i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static async Task RunAsync(EmptyListSession list, bool compact, Func<WorkspaceViewModel, ConversationListView, Window, Task> body)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                WorkspaceViewModel vm = list.Create();
                await using (vm.ConfigureAwait(true))
                {
                    await vm.InitializeAsync().ConfigureAwait(true);
                    vm.Navigation.IsCompactLayout = compact;
                    ConversationListView view = new() { DataContext = vm };
                    Window window = HeadlessWindows.Track(new Window { Width = compact ? 390 : 340, Height = 700, Content = view }).Themed();
                    window.Show();
                    try
                    {
                        Pump();
                        await body(vm, view, window).ConfigureAwait(true);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }
}
