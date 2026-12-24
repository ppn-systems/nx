// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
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
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Conversations;

/// <summary>Headless end-to-end tests of the sidebar-wide message search.</summary>
[Collection("Headless")]
public sealed class HeadlessSidebarMessageSearchTests
{
    [Fact]
    public async Task SidebarSearch_TypeUnaccentedQuery_ShowsRoomAndMessageSections_AndClickJumpsToMessage()
    {
        await RunAsync(async (vm, view, showcase, time) =>
        {
            Guid roomId = vm.Room.ActiveRoomId;
            _ = showcase.SimulateIncomingMessage(roomId, "An", "Đặng Quốc Việt đã gửi báo cáo tuần");
            Pump();

            TextBox box = view.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "SearchInput");
            box.Text = "dang quoc viet";
            Pump();
            time.Advance(SidebarMessageSearchViewModel.Debounce);
            await vm.ConversationList.MessageSearch.Settled.ConfigureAwait(true);
            Pump();

            Control results = view.GetVisualDescendants().OfType<Control>().First(c => c.Name == "SidebarSearchResults");
            Assert.True(results.IsVisible);
            Control section = view.GetVisualDescendants().OfType<Control>().First(c => c.Name == "SidebarMessageResults");
            List<Button> hits = [.. section.GetVisualDescendants().OfType<Button>().Where(b => b.Name == "SidebarMessageHitButton")];
            Button button = Assert.Single(hits);
            SidebarMessageHitViewModel hit = Assert.IsType<SidebarMessageHitViewModel>(button.DataContext);
            Assert.Contains("Đặng", hit.SnippetMatch, StringComparison.Ordinal);

            button.Command!.Execute(null);
            await Task.Yield();
            Pump();

            Assert.Equal(hit.RoomId, vm.Room.ActiveRoomId);
            MessageEntryViewModel target = vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().First(m => m.MessageId == hit.MessageId);
            Assert.True(target.IsHighlighted);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task SidebarSearch_ClearingTheBox_HidesResultsAndRestoresList()
    {
        await RunAsync(async (vm, view, showcase, time) =>
        {
            _ = showcase.SimulateIncomingMessage(vm.Room.ActiveRoomId, "An", "Đặng Quốc Việt đã gửi báo cáo tuần");
            TextBox box = view.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "SearchInput");
            box.Text = "dang quoc viet";
            time.Advance(SidebarMessageSearchViewModel.Debounce);
            await vm.ConversationList.MessageSearch.Settled.ConfigureAwait(true);
            Pump();
            Control results = view.GetVisualDescendants().OfType<Control>().First(c => c.Name == "SidebarSearchResults");
            Assert.True(results.IsVisible);

            box.Text = string.Empty;
            Pump();

            Assert.False(results.IsVisible);
            Assert.False(vm.ConversationList.MessageSearch.IsActive);
            Control list = view.GetVisualDescendants().OfType<Control>().First(c => c.Name == "ConversationsListBox");
            Assert.True(list.IsVisible);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task SidebarSearch_SingleCharacter_DoesNotShowMessageSection()
    {
        await RunAsync(async (vm, view, showcase, time) =>
        {
            _ = showcase;
            TextBox box = view.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "SearchInput");
            box.Text = "d";
            time.Advance(SidebarMessageSearchViewModel.Debounce);
            await vm.ConversationList.MessageSearch.Settled.ConfigureAwait(true);
            Pump();

            Control results = view.GetVisualDescendants().OfType<Control>().First(c => c.Name == "SidebarSearchResults");
            Assert.False(results.IsVisible);
            Assert.Empty(vm.ConversationList.MessageSearch.Results);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task SidebarSearch_AFullPage_OffersTheNext_ByKeyboard_UnderItsName()
    {
        await RunAsync(async (vm, view, showcase, time) =>
        {
            Guid roomId = vm.Room.ActiveRoomId;
            for (int i = 0; i < SidebarMessageSearchViewModel.PageSize + 2; i++)
            {
                time.Advance(TimeSpan.FromSeconds(1));
                _ = showcase.SimulateIncomingMessage(roomId, "An", "báo cáo tuần " + i);
            }

            TextBox box = view.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "SearchInput");
            box.Text = "bao cao tuan";
            Pump();
            time.Advance(SidebarMessageSearchViewModel.Debounce);
            await vm.ConversationList.MessageSearch.Settled.ConfigureAwait(true);
            Pump();
            Button more = view.GetVisualDescendants().OfType<Button>().First(b => b.Name == "SidebarSearchLoadMore");
            Assert.True(more.IsEffectivelyVisible);
            Assert.Equal(vm.L.SearchLoadMore, AutomationProperties.GetName(more));
            Assert.Equal(SidebarMessageSearchViewModel.PageSize, vm.ConversationList.MessageSearch.Results.Count);

            Assert.True(more.Focus(NavigationMethod.Tab));
            Window window = (Window)TopLevel.GetTopLevel(view)!;
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Pump();
            time.Advance(TimeSpan.FromMilliseconds(1));
            await vm.ConversationList.MessageSearch.Settled.ConfigureAwait(true);
            Pump();

            Assert.Equal(SidebarMessageSearchViewModel.PageSize + 2, vm.ConversationList.MessageSearch.Results.Count);
            Assert.False(more.IsEffectivelyVisible);
        }).ConfigureAwait(true);
    }

    private static void Pump()
    {
        for (int i = 0; i < 12; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static async Task RunAsync(Func<WorkspaceViewModel, ConversationListView, ShowcaseWorkspaceSession, FakeTimeProvider, Task> body)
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

                        ConversationListView view = new() { DataContext = vm };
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
