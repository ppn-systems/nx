// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation.Peers;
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

/// <summary>Headless checks of the media storage panel multi-select mode.</summary>
[Collection("Headless")]
public sealed class SharedMediaMultiSelectHeadlessTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-000000001001");
    private const string PdfName = "Ke_Hoach_Trien_Khai_Dot_2.pdf";

    [Fact]
    public async Task SelectButton_ShowsCheckBoxesAndCount_AndTapToggles()
        => await RunAsync((vm, view) =>
        {
            vm.Room.DetailsDrawer.OpenFilesCommand.Execute(null);
            Pump();
            Assert.Empty(Visible<Button>(view, "MediaItemSelectToggle"));
            Button enter = Assert.Single(Visible<Button>(view, "MediaSelectEnter"));

            enter.Command!.Execute(null);
            Pump();
            Assert.Empty(Visible<Button>(view, "MediaSelectEnter"));

            foreach (System.Windows.Input.ICommand open in new System.Windows.Input.ICommand[] { vm.Room.DetailsDrawer.OpenPhotosVideosCommand, vm.Room.DetailsDrawer.OpenFilesCommand, vm.Room.DetailsDrawer.OpenLinksCommand })
            {
                open.Execute(null);
                vm.MessageTimeline.SharedMedia.EnterSelectionCommand.Execute(null);
                Pump();
                int rows = view.GetVisualDescendants().OfType<Border>().Count(b => b.Name == "SharedMediaItemRow" && b.IsEffectivelyVisible);
                Assert.True(rows > 0);
                Assert.Equal(rows, Visible<CheckBox>(view, "MediaItemSelectCheck").Count);
                TextBlock count = Assert.Single(Visible<TextBlock>(view, "MediaSelectionCount"));
                Assert.Equal(vm.MessageTimeline.SharedMedia.SelectedCountText, count.Text);
            }

            vm.Room.DetailsDrawer.OpenFilesCommand.Execute(null);
            vm.MessageTimeline.SharedMedia.EnterSelectionCommand.Execute(null);
            Pump();
            Button toggle = Visible<Button>(view, "MediaItemSelectToggle").First();
            CheckBox check = toggle.GetVisualDescendants().OfType<CheckBox>().Single();
            Assert.False(check.IsChecked);
            toggle.Command!.Execute(null);
            Pump();
            Assert.True(check.IsChecked);
            Assert.Equal(1, vm.MessageTimeline.SharedMedia.SelectedCount);
            Assert.Equal("Đã chọn 1", Assert.Single(Visible<TextBlock>(view, "MediaSelectionCount")).Text);
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SelectToggle_InAList_SaysTheActionTheFileAndWhetherItIsSelected(bool links)
        => await RunAsync((vm, view) =>
        {
            (links ? vm.Room.DetailsDrawer.OpenLinksCommand : vm.Room.DetailsDrawer.OpenFilesCommand).Execute(null);
            vm.MessageTimeline.SharedMedia.EnterSelectionCommand.Execute(null);
            Pump();
            Button toggle = Visible<Button>(view, "MediaItemSelectToggle").First();
            SharedMediaEntryViewModel entry = Assert.IsType<SharedMediaEntryViewModel>(toggle.DataContext);
            AutomationPeer peer = ControlAutomationPeer.CreatePeerForElement(toggle);
            Assert.Equal($"{vm.L.MediaSelectButton}: {entry.FileName}", peer.GetName());
            Assert.Equal(vm.L.NotSelectedState, peer.GetItemStatus());

            toggle.Command!.Execute(null);
            Pump();

            Assert.Equal(vm.L.SelectedState, peer.GetItemStatus());
        });

    [Fact]
    public async Task SelectionMode_BulkButtons_FollowBlockedState()
        => await RunAsync(async (vm, view) =>
        {
            vm.Room.DetailsDrawer.OpenFilesCommand.Execute(null);
            vm.MessageTimeline.SharedMedia.EnterSelectionCommand.Execute(null);
            vm.MessageTimeline.SharedMedia.Files.Single(e => e.FileName == PdfName).ToggleSelectionCommand.Execute(null);
            Pump();
            _ = Assert.Single(Visible<Button>(view, "MediaSelectionDownload"));
            _ = Assert.Single(Visible<Button>(view, "MediaSelectionDeleteForMe"));

            vm.Room.CanManageActiveRoom = true;
            await vm.Room.RoomActions.SharingBlocked.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();
            Assert.True(vm.Room.IsActiveRoomSharingBlocked);
            Assert.Empty(Visible<Button>(view, "MediaSelectionDownload"));
            _ = Assert.Single(Visible<Button>(view, "MediaSelectionDeleteForMe"));

            await vm.Room.RoomActions.SharingBlocked.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            Pump();
            Assert.False(vm.Room.IsActiveRoomSharingBlocked);
            _ = Assert.Single(Visible<Button>(view, "MediaSelectionDownload"));
            _ = Assert.Single(Visible<Button>(view, "MediaSelectionDeleteForMe"));
        });

    [Fact]
    public async Task SelectionMode_RowRightClick_StillOpensTheContextMenu()
        => await RunAsync((vm, view) =>
        {
            vm.Room.DetailsDrawer.OpenFilesCommand.Execute(null);
            vm.MessageTimeline.SharedMedia.EnterSelectionCommand.Execute(null);
            Pump();
            Border file = view.GetVisualDescendants().OfType<Border>()
                .First(b => b.Name == "SharedMediaItemRow" && b.IsEffectivelyVisible && b.DataContext is SharedMediaEntryViewModel e && e.FileName == PdfName);
            Window window = Assert.IsType<Window>(TopLevel.GetTopLevel(file));
            TextBlock target = file.GetVisualDescendants().OfType<TextBlock>().First(t => t.IsEffectivelyVisible && t.Bounds.Width > 0);
            Point center = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
            window.MouseMove(center);
            window.MouseDown(center, MouseButton.Right);
            window.MouseUp(center, MouseButton.Right);
            Pump();
            Assert.True(file.ContextMenu!.IsOpen);
        });

    [Fact]
    public async Task SwitchingTab_LeavesSelectionMode()
        => await RunAsync((vm, view) =>
        {
            vm.Room.DetailsDrawer.OpenFilesCommand.Execute(null);
            vm.MessageTimeline.SharedMedia.EnterSelectionCommand.Execute(null);
            vm.MessageTimeline.SharedMedia.Files.Single(e => e.FileName == PdfName).ToggleSelectionCommand.Execute(null);
            Pump();
            _ = Assert.Single(Visible<TextBlock>(view, "MediaSelectionCount"));

            vm.Room.DetailsDrawer.OpenLinksCommand.Execute(null);
            Pump();
            Assert.Empty(Visible<TextBlock>(view, "MediaSelectionCount"));
            _ = Assert.Single(Visible<Button>(view, "MediaSelectEnter"));
            Assert.Empty(Visible<CheckBox>(view, "MediaItemSelectCheck"));
        });

    private static System.Collections.Generic.List<T> Visible<T>(ConversationDetailsView view, string name)
        where T : Control
        => [.. view.GetVisualDescendants().OfType<T>().Where(c => c.Name == name && c.IsEffectivelyVisible)];

    private static void Pump()
    {
        for (int i = 0; i < 12; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
        }
    }

    private static async Task RunAsync(Func<WorkspaceViewModel, ConversationDetailsView, Task> body)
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
                            await body(vm, view).ConfigureAwait(true);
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

    private static Task RunAsync(Action<WorkspaceViewModel, ConversationDetailsView> body)
        => RunAsync((vm, view) =>
        {
            body(vm, view);
            return Task.CompletedTask;
        });
}
