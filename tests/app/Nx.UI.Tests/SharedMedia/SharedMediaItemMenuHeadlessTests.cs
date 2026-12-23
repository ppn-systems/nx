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
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Views;
using Nx.UI.Core.Localization;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Xunit;

namespace Nx.UI.Tests.SharedMedia;

/// <summary>Headless checks of the right-click context menu on shared-media rows in the media storage tabs.</summary>
[Collection("Headless")]
public sealed class SharedMediaItemMenuHeadlessTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-000000001001");
    private const string PdfName = "Ke_Hoach_Trien_Khai_Dot_2.pdf";
    private const string LinkUrl = "https://tai-lieu.ppnsystems.vn/tien-do-thang";

    private static readonly string[] s_allItems = ["MediaItemCopy", "MediaItemForward", "MediaItemSaveToDevice", "MediaItemJumpToMessage", "MediaItemDownload", "MediaItemDeleteForMe"];

    [Fact]
    public async Task Menu_NotBlocked_ShowsAllItemsPerKind()
        => await RunAsync((vm, view, _) =>
        {
            OpenTab(vm, vm.Room.DetailsDrawer.OpenPhotosVideosCommand);
            Border photo = Row(view, e => e.IsImage);
            AssertVisible(OpenMenu(photo), s_allItems);

            OpenTab(vm, vm.Room.DetailsDrawer.OpenFilesCommand);
            Border file = Row(view, e => e.FileName == PdfName);
            AssertVisible(OpenMenu(file), s_allItems.Where(n => n != "MediaItemCopy"));

            OpenTab(vm, vm.Room.DetailsDrawer.OpenLinksCommand);
            Border link = Row(view, e => e.FileName == LinkUrl);
            ContextMenu menu = OpenMenu(link);
            AssertVisible(menu, s_allItems.Where(n => n is not ("MediaItemSaveToDevice" or "MediaItemDownload")));

            Assert.Equal(vm.L.MediaItemMenuCopy, Item(menu, "MediaItemCopy").Header);
            Assert.Equal(vm.L.MediaItemMenuForward, Item(menu, "MediaItemForward").Header);
            Assert.Equal(vm.L.MediaItemMenuSaveToDevice, Item(menu, "MediaItemSaveToDevice").Header);
            Assert.Equal(vm.L.MediaItemMenuJumpToMessage, Item(menu, "MediaItemJumpToMessage").Header);
            Assert.Equal(vm.L.MediaItemMenuDownload, Item(menu, "MediaItemDownload").Header);
            Assert.Equal(vm.L.MessageActionDeleteForMe, Item(menu, "MediaItemDeleteForMe").Header);
            Assert.Equal("Sao chép", vm.L.MediaItemMenuCopy);
            Assert.Equal("Xem tin nhắn gốc", vm.L.MediaItemMenuJumpToMessage);
        });

    [Fact]
    public async Task Menu_Blocked_HidesCopyForwardSaveDownload_KeepsJumpAndDelete()
        => await RunAsync(async (vm, view, _) =>
        {
            string[] kept = ["MediaItemJumpToMessage", "MediaItemDeleteForMe"];

            // Open while not blocked, then block, then reopen: visibility must update live.
            OpenTab(vm, vm.Room.DetailsDrawer.OpenFilesCommand);
            Border file = Row(view, e => e.FileName == PdfName);
            AssertVisible(OpenMenu(file), s_allItems.Where(n => n != "MediaItemCopy"));
            file.ContextMenu!.Close();

            vm.Room.CanManageActiveRoom = true;
            await vm.Room.RoomActions.SharingBlocked.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();
            Assert.True(vm.Room.IsActiveRoomSharingBlocked);

            AssertVisible(OpenMenu(file), kept);
            file.ContextMenu!.Close();

            OpenTab(vm, vm.Room.DetailsDrawer.OpenPhotosVideosCommand);
            AssertVisible(OpenMenu(Row(view, e => e.IsImage)), kept);

            OpenTab(vm, vm.Room.DetailsDrawer.OpenLinksCommand);
            AssertVisible(OpenMenu(Row(view, e => e.FileName == LinkUrl)), kept);
        });

    [Fact]
    public async Task Menu_Blocked_FileRow_RightClickStillOpensTheMenu()
        => await RunAsync(async (vm, view, _) =>
        {
            OpenTab(vm, vm.Room.DetailsDrawer.OpenFilesCommand);

            // Control: a real right-click opens the menu while the room is not blocked (proves the harness gesture works).
            Border file = Row(view, e => e.FileName == PdfName);
            RightClick(file);
            Assert.True(file.ContextMenu!.IsOpen);
            file.ContextMenu.Close();
            Pump();
            Assert.False(file.ContextMenu.IsOpen);

            vm.Room.CanManageActiveRoom = true;
            await vm.Room.RoomActions.SharingBlocked.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();
            Assert.True(vm.Room.IsActiveRoomSharingBlocked);

            file = Row(view, e => e.FileName == PdfName);
            RightClick(file);
            Assert.True(file.ContextMenu!.IsOpen);
        });

    [Fact]
    public async Task Menu_Forward_ItemOpensShareModal()
        => await RunAsync((vm, view, _) =>
        {
            OpenTab(vm, vm.Room.DetailsDrawer.OpenFilesCommand);
            ContextMenu menu = OpenMenu(Row(view, e => e.FileName == PdfName));
            MenuItem forward = Item(menu, "MediaItemForward");
            Assert.True(forward.IsVisible);

            forward.Command!.Execute(null);
            Pump();

            Assert.True(vm.MessageTimeline.ShareModal.IsOpen);
        });

    [Fact]
    public async Task Menu_EveryItem_ReachesItsCommand_InAllThreeLists()
        => await RunAsync((vm, view, _) =>
        {
            AssertCommands(vm, vm.Room.DetailsDrawer.OpenPhotosVideosCommand, view, e => e.IsImage);
            AssertCommands(vm, vm.Room.DetailsDrawer.OpenFilesCommand, view, e => e.FileName == PdfName);
            AssertCommands(vm, vm.Room.DetailsDrawer.OpenLinksCommand, view, e => e.FileName == LinkUrl);
        });

    private static void AssertCommands(WorkspaceViewModel vm, System.Windows.Input.ICommand tab, ConversationDetailsView view, Func<SharedMediaEntryViewModel, bool> match)
    {
        OpenTab(vm, tab);
        Border row = Row(view, match);
        SharedMediaEntryViewModel entry = Assert.IsType<SharedMediaEntryViewModel>(row.DataContext);
        ContextMenu menu = OpenMenu(row);

        Assert.Same(entry.CopyCommand, Item(menu, "MediaItemCopy").Command);
        Assert.Same(entry.ForwardCommand, Item(menu, "MediaItemForward").Command);
        Assert.Same(entry.SaveToDeviceCommand, Item(menu, "MediaItemSaveToDevice").Command);
        Assert.Same(entry.JumpToMessageCommand, Item(menu, "MediaItemJumpToMessage").Command);
        Assert.Same(entry.DownloadCommand, Item(menu, "MediaItemDownload").Command);
        Assert.Same(entry.DeleteForMeCommand, Item(menu, "MediaItemDeleteForMe").Command);
        menu.Close();
        Pump();
    }

    private static void OpenTab(WorkspaceViewModel vm, System.Windows.Input.ICommand open)
    {
        _ = vm;
        open.Execute(null);
        Pump();
    }

    private static Border Row(ConversationDetailsView view, Func<SharedMediaEntryViewModel, bool> match)
        => view.GetVisualDescendants().OfType<Border>()
            .Single(b => b.Name == "SharedMediaItemRow" && b.IsEffectivelyVisible && b.DataContext is SharedMediaEntryViewModel e && match(e));

    private static void RightClick(Border row)
    {
        // Click the file-name text: the headless theme leaves plain button backgrounds un-hittable, text always is.
        Window window = Assert.IsType<Window>(TopLevel.GetTopLevel(row));
        TextBlock target = row.GetVisualDescendants().OfType<TextBlock>().First(t => t.IsEffectivelyVisible && t.Bounds.Width > 0);
        Point center = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
        window.MouseMove(center);
        window.MouseDown(center, MouseButton.Right);
        window.MouseUp(center, MouseButton.Right);
        Pump();
    }

    private static ContextMenu OpenMenu(Border row)
    {
        ContextMenu menu = row.ContextMenu ?? throw new InvalidOperationException("Row has no ContextMenu.");
        menu.Open(row);
        Pump();
        return menu;
    }

    private static MenuItem Item(ContextMenu menu, string name)
        => menu.Items.OfType<MenuItem>().Single(m => m.Name == name);

    private static void AssertVisible(ContextMenu menu, IEnumerable<string> expectedVisible)
    {
        HashSet<string> expected = [.. expectedVisible];
        foreach (string name in s_allItems)
        {
            Assert.Equal(expected.Contains(name), Item(menu, name).IsVisible);
        }
    }

    private static void Pump()
    {
        for (int i = 0; i < 12; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static async Task RunAsync(Func<WorkspaceViewModel, ConversationDetailsView, FakeTimeProvider, Task> body)
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;
        _ = await session.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero));
                ShowcaseWorkspaceSession showcase = new(time);
                await using (showcase.ConfigureAwait(true))
                {
                    WorkspaceViewModel vm = new(
                        showcase,
                        new SynchronousUIDispatcher(),
                        new LocalizationService(),
                        new InMemoryFilePickerService(),
                        time,
                        clipboardTextWriter: _ => Task.CompletedTask,
                        clipboardImageWriter: _ => Task.CompletedTask);
                    await using (vm.ConfigureAwait(true))
                    {
                        await vm.InitializeAsync().ConfigureAwait(true);
                        await vm.SelectRoomAsync(s_room).ConfigureAwait(true);
                        ConversationDetailsView view = new() { DataContext = vm, Width = DetailsPaneWidths.Panel };
                        Window window = HeadlessWindows.Track(new Window { Width = DetailsPaneWidths.Panel, Height = 1200, Content = view });
                        window.Show();
                        try
                        {
                            Pump();
                            await body(vm, view, time).ConfigureAwait(true);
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

    private static Task RunAsync(Action<WorkspaceViewModel, ConversationDetailsView, FakeTimeProvider> body)
        => RunAsync((vm, view, time) =>
        {
            body(vm, view, time);
            return Task.CompletedTask;
        });
}
