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
using Nx.UI.Components.Views.Details;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Platform;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Rooms;
using Xunit;

namespace Nx.UI.Tests.Rooms;

/// <summary>Search is offered only where the server can answer it: not in oversee mode, not in customer messages.</summary>
[Collection("Headless")]
public sealed class HeadlessSearchOfferedTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HeaderButton_IsShownToAMember_AndHiddenInOverseeMode(bool compact)
    {
        await RunAsync(async vm =>
        {
            vm.SetCompactLayout(compact);
            TimelineHeaderView view = new() { DataContext = vm };
            using IDisposable window = Show(view);

            _ = Assert.Single(ShownSearchButtons(view, vm));

            vm.Room.IsOverseeReadOnly = true;
            Pump();
            Assert.Empty(ShownSearchButtons(view, vm));

            vm.Room.IsOverseeReadOnly = false;
            Pump();
            _ = Assert.Single(ShownSearchButtons(view, vm));
            await Task.CompletedTask.ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task QuickAction_IsShownToAMember_AndHiddenInOverseeMode()
    {
        await RunAsync(async vm =>
        {
            RoomQuickActionsView view = new() { DataContext = vm };
            using IDisposable window = Show(view);
            Button action = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "QuickActionSearchButton");

            Assert.True(action.IsVisible);

            vm.Room.IsOverseeReadOnly = true;
            Pump();
            Assert.False(action.IsVisible);
            await Task.CompletedTask.ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task OverseenRoom_CannotOpenTheSearch_AndAMemberRoomCanAgain()
    {
        await RunAsync(async vm =>
        {
            Guid member = vm.Room.ActiveRoomId;
            vm.Room.DetailsDrawer.OpenSearchInChatCommand.Execute(null);
            Assert.True(vm.Room.DetailsDrawer.IsSearchInChat);

            // The offline fake already lists its overseen room: closed, then opened as a listing.
            await vm.Oversee.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            await vm.Oversee.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            await vm.SelectRoomAsync(vm.Oversee.Rooms.Single().RoomId).ConfigureAwait(true);

            Assert.True(vm.Room.IsOverseeReadOnly);
            Assert.False(vm.Room.DetailsDrawer.IsSearchInChat);
            Assert.False(vm.Room.DetailsDrawer.OpenSearchInChatCommand.CanExecute(null));

            await vm.SelectRoomAsync(member).ConfigureAwait(true);
            Assert.True(vm.Room.DetailsDrawer.OpenSearchInChatCommand.CanExecute(null));
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task RoomThatTurnsOverseenOnScreen_ClosesTheSearch_AndTellsTheCommandsSubscribers()
    {
        await RunAsync(async vm =>
        {
            vm.Room.DetailsDrawer.OpenSearchInChatCommand.Execute(null);
            int asked = 0;
            vm.Room.DetailsDrawer.OpenSearchInChatCommand.CanExecuteChanged += (_, _) => asked++;

            vm.Room.IsOverseeReadOnly = true;

            Assert.Equal(DetailsSubPane.Overview, vm.Room.DetailsDrawer.SubPane);
            Assert.True(asked > 0);
            await Task.CompletedTask.ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData("vi-VN", "Không tìm được trong tin nhắn với khách hàng. Chỉ tìm theo tên và tiêu đề.")]
    [InlineData("en-US", "Messages with customers can't be searched. Only names and titles are.")]
    public async Task CustomerSection_ShowsTheLine_AndTheSearchReturnsInAnotherSection(string culture, string line)
    {
        await RunAsync(async (vm, time) =>
        {
            vm.L.Locale = culture == "en-US" ? AppLocale.English : AppLocale.Vietnamese;
            ConversationListView view = new() { DataContext = vm };
            using IDisposable window = Show(view);
            SidebarMessageSearchViewModel search = vm.ConversationList.MessageSearch;

            // Words of an internal room, so that the search has something to find once it is asked.
            vm.ConversationList.SearchQuery = "an";
            await SettleAsync(search, time).ConfigureAwait(true);
            Assert.NotEmpty(search.Results);
            Assert.False(Line(view).IsVisible);

            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            await SettleAsync(search, time).ConfigureAwait(true);

            Assert.True(Line(view).IsEffectivelyVisible);
            Assert.Equal(line, Line(view).Text);
            Assert.Empty(search.Results);
            Assert.DoesNotContain(
                view.GetVisualDescendants().OfType<TextBlock>(),
                t => t.IsEffectivelyVisible && (t.Text == vm.L.SidebarSearchNoMessages || t.Text == vm.L.SidebarSearchSearching));

            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
            await SettleAsync(search, time).ConfigureAwait(true);

            Assert.False(Line(view).IsVisible);
            Assert.NotEmpty(search.Results);
        }).ConfigureAwait(true);
    }

    // The strangers filter moves to internal chat without the section bar.
    [Fact]
    public async Task LeavingTheCustomerSectionByAnotherWay_SearchesAgain()
    {
        await RunAsync(async (vm, time) =>
        {
            SidebarMessageSearchViewModel search = vm.ConversationList.MessageSearch;
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            vm.ConversationList.SearchQuery = "an";
            Assert.True(search.IsNotSearched);

            await vm.OpenStrangersFilterCommand.ExecuteAsync(null).ConfigureAwait(true);
            await SettleAsync(search, time).ConfigureAwait(true);

            Assert.False(search.IsNotSearched);
            Assert.NotEmpty(search.Results);
        }).ConfigureAwait(true);
    }

    private static TextBlock Line(ConversationListView view)
        => view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "SidebarSearchNotSearched");

    private static List<Button> ShownSearchButtons(TimelineHeaderView view, WorkspaceViewModel vm)
        => [.. view.GetVisualDescendants().OfType<Button>()
            .Where(b => ReferenceEquals(b.Command, vm.Room.DetailsDrawer.OpenSearchInChatCommand) && b.IsEffectivelyVisible)];

    private static async Task SettleAsync(SidebarMessageSearchViewModel search, FakeTimeProvider time)
    {
        time.Advance(SidebarMessageSearchViewModel.Debounce);
        await search.Settled.ConfigureAwait(true);
        Pump();
    }

    private static IDisposable Show(Control view)
    {
        Window window = HeadlessWindows.Track(new Window { Width = 900, Height = 800, Content = view });
        window.Show();
        Pump();
        return new Closer(window);
    }

    private static void Pump()
    {
        for (int i = 0; i < 12; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static Task RunAsync(Func<WorkspaceViewModel, Task> body) => RunAsync((vm, _) => body(vm));

    private static async Task RunAsync(Func<WorkspaceViewModel, FakeTimeProvider, Task> body)
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;
        _ = await session.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero));
                ShowcaseWorkspaceSession showcase = new(time);
                showcase.SetOverseePermission(true);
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

                        await body(vm, time).ConfigureAwait(true);
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private sealed class Closer(Window window) : IDisposable
    {
        public void Dispose() => window.Close();
    }
}
