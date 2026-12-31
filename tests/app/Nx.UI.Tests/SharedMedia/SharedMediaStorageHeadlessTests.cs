// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Core.Text;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Xunit;

namespace Nx.UI.Tests.SharedMedia;

/// <summary>Headless checks of the media storage pane (tabs, filters, date-grouped rows) in the details drawer.</summary>
[Collection("Headless")]
public sealed class SharedMediaStorageHeadlessTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-000000001001");
    private const string PdfName = "Ke_Hoach_Trien_Khai_Dot_2.pdf";
    private const string SentName = "kiem-tra-tai-xuong.pdf";

    [Fact]
    public async Task ViewAll_Files_ShowsThreeTabsSearchBoxFiltersAndDateGroupedRow()
        => await RunAsync((vm, view, time) =>
        {
            vm.Room.DetailsDrawer.OpenFilesCommand.Execute(null);
            HeadlessPump.Run();

            Assert.True(Named<StackPanel>(view, "MediaStoragePane").IsEffectivelyVisible);
            _ = Named<Button>(view, "MediaStorageTabPhotosVideos");
            _ = Named<Button>(view, "MediaStorageTabFiles");
            _ = Named<Button>(view, "MediaStorageTabLinks");
            Assert.True(Named<TextBox>(view, "MediaStorageSearchBox", visibleOnly: true).IsEffectivelyVisible);
            _ = Named<Button>(view, "MediaStorageSenderFilter", visibleOnly: true);
            _ = Named<ComboBox>(view, "MediaStorageTypeFilter", visibleOnly: true);
            _ = Named<ComboBox>(view, "MediaStorageTimeFilter", visibleOnly: true);

            string header = RelativeTimeFormatter.FormatDateHeader(vm.MessageTimeline.SharedMedia.Files[0].CreatedAtUtc, time.GetUtcNow(), vm.L);
            Assert.Contains(Texts(view), t => t == header);
            Assert.Contains(Texts(view), t => t == PdfName);
            Assert.Equal(vm.L.DetailsMediaStorageHeaderTitle, vm.Room.DetailsDrawer.HeaderTitle);

            vm.MessageTimeline.SharedMedia.FilesTab.Query = "khong-co-gi";
            HeadlessPump.Run();

            Assert.Contains(Texts(view), t => t == vm.L.MediaStorageNoMatchesText);
            Assert.DoesNotContain(Texts(view), t => t == PdfName);
        });

    [Fact]
    public async Task PhotosTab_HasNoSearchBox_AndShowsTheSeededImageTile()
        => await RunAsync((vm, view, time) =>
        {
            vm.Room.DetailsDrawer.OpenPhotosVideosCommand.Execute(null);
            HeadlessPump.Run();

            Assert.DoesNotContain(view.GetVisualDescendants().OfType<TextBox>(), t => t.Name == "MediaStorageSearchBox" && t.IsEffectivelyVisible);
            List<Button> tiles = [.. view.GetVisualDescendants().OfType<Button>()
                .Where(b => b.IsEffectivelyVisible && b.DataContext is SharedMediaEntryViewModel { IsImage: true })];
            _ = Assert.Single(tiles);
        });

    [Fact]
    public async Task LinksTab_ShowsUrlAndHost()
        => await RunAsync((vm, view, time) =>
        {
            vm.Room.DetailsDrawer.OpenLinksCommand.Execute(null);
            HeadlessPump.Run();

            List<string?> texts = Texts(view);
            Assert.Contains(texts, t => t == "https://tai-lieu.ppnsystems.vn/tien-do-thang");
            Assert.Contains(texts, t => t == "tai-lieu.ppnsystems.vn");
            Assert.True(Named<StackPanel>(view, "MediaStoragePane").IsEffectivelyVisible);
        });

    [Fact]
    public async Task FilesTab_DownloadButtonDisabled_WhenRoomSharingIsBlocked()
    {
        // The seeded PDF has no stored object, so send a real file: its row downloads for real while the room is open.
        InMemoryFilePickerService picker = new();
        picker.NextFiles.Add(new PickedMediaFile { FileName = SentName, ContentType = "application/pdf", Data = new byte[256], ImageWidth = 10, ImageHeight = 10 });
        await RunAsync(async (vm, view, time) =>
        {
            await vm.MessageComposer.Attachments.PickAndSendFileCommand.ExecuteAsync(null).ConfigureAwait(true);
            await vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
            vm.MessageTimeline.SharedMedia.Rebuild(s_room);
            vm.Room.DetailsDrawer.OpenFilesCommand.Execute(null);
            HeadlessPump.Run();
            Button FileRow() => view.GetVisualDescendants().OfType<Button>()
                .Single(b => b.IsEffectivelyVisible && b.DataContext is SharedMediaEntryViewModel { FileName: SentName });
            Assert.True(FileRow().IsEnabled);

            // Positive control: the same click saves the file while the room is not blocked.
            await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)FileRow().Command!).ExecuteAsync(null).ConfigureAwait(true);
            HeadlessPump.Run();
            Assert.Contains(SentName, picker.SavedFiles);
            int saved = picker.SavedFiles.Count;

            vm.Room.CanManageActiveRoom = true;
            await vm.Room.RoomActions.SharingBlocked.ToggleCommand.ExecuteAsync(null).ConfigureAwait(true);
            HeadlessPump.Run();

            Assert.True(vm.Room.IsActiveRoomSharingBlocked);
            Assert.False(((SharedMediaEntryViewModel)FileRow().DataContext!).CanDownload);
            Assert.True(FileRow().Opacity < 1);
            await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)FileRow().Command!).ExecuteAsync(null).ConfigureAwait(true);
            HeadlessPump.Run();
            Assert.Equal(saved, picker.SavedFiles.Count);
            Assert.Empty(picker.RevealedFiles);
            Assert.Empty(picker.SavedToDownloads);
        }, picker).ConfigureAwait(true);
    }

    [Fact]
    public async Task PhotosAndLinksTabs_HaveNoTypeFilter()
        => await RunAsync((vm, view, time) =>
        {
            vm.Room.DetailsDrawer.OpenPhotosVideosCommand.Execute(null);
            HeadlessPump.Run();
            Assert.DoesNotContain(view.GetVisualDescendants().OfType<ComboBox>(), c => c.Name == "MediaStorageTypeFilter" && c.IsEffectivelyVisible);

            vm.Room.DetailsDrawer.OpenLinksCommand.Execute(null);
            HeadlessPump.Run();
            Assert.DoesNotContain(view.GetVisualDescendants().OfType<ComboBox>(), c => c.Name == "MediaStorageTypeFilter" && c.IsEffectivelyVisible);
        });

    [Fact]
    public async Task FilesTab_TypeFilter_PdfKeepsTheSeededPdf_WordShowsTheNoMatchesText()
        => await RunAsync((vm, view, time) =>
        {
            vm.Room.DetailsDrawer.OpenFilesCommand.Execute(null);
            HeadlessPump.Run();
            SharedMediaTabViewModel tab = vm.MessageTimeline.SharedMedia.FilesTab;

            tab.SelectedType = tab.TypeOptions.Single(o => o.Kind == SharedMediaKind.Pdf);
            HeadlessPump.Run();
            Assert.Contains(Texts(view), t => t == PdfName);

            tab.SelectedType = tab.TypeOptions.Single(o => o.Kind == SharedMediaKind.Word);
            HeadlessPump.Run();
            Assert.DoesNotContain(Texts(view), t => t == PdfName);
            Assert.Contains(Texts(view), t => t == vm.L.MediaStorageNoMatchesText);
        });

    [Fact]
    public async Task FilesTab_TheFilters_AreReadByTheirNameAndWhatIsChosen()
        => await RunAsync((vm, view, time) =>
        {
            vm.Room.DetailsDrawer.OpenFilesCommand.Execute(null);
            HeadlessPump.Run();
            SharedMediaTabViewModel tab = vm.MessageTimeline.SharedMedia.FilesTab;
            tab.SelectedType = tab.TypeOptions.Single(o => o.Kind == SharedMediaKind.Pdf);
            tab.SelectedTime = tab.TimeOptions.Single(o => o.Range == SharedMediaTimeRange.Custom);
            HeadlessPump.Run();

            foreach ((string id, string label, string[] offered) in new (string, string, string[])[]
            {
                ("MediaStorageTypeFilter", tab.SelectedType.Label, [.. tab.TypeOptions.Select(o => o.Label)]),
                ("MediaStorageTimeFilter", tab.SelectedTime.Label, [.. tab.TimeOptions.Select(o => o.Label)]),
            })
            {
                ComboBox box = Named<ComboBox>(view, id, visibleOnly: true);
                AutomationPeer peer = AutomationTree.Peer(box);
                Assert.False(string.IsNullOrWhiteSpace(peer.GetName()));
                Assert.Equal(label, peer.GetProvider<IValueProvider>()!.Value);
                box.IsDropDownOpen = true;
                HeadlessPump.Run();
                ComboBoxItem[] items = [.. box.GetRealizedContainers().Cast<ComboBoxItem>()];
                Assert.Equal(offered, items.Select(i => AutomationTree.Peer(i).GetName()));
                Array.ForEach(items, i => AutomationTree.AssertSaidOnce(AutomationTree.Peer(i)));
                box.IsDropDownOpen = false;
                HeadlessPump.Run();
            }
        });

    [Fact]
    public async Task FilesTab_CustomRange_ShowsTwoDatePickers_AndFiltersByLocalDay()
        => await RunAsync((vm, view, time) =>
        {
            vm.Room.DetailsDrawer.OpenFilesCommand.Execute(null);
            HeadlessPump.Run();
            SharedMediaTabViewModel tab = vm.MessageTimeline.SharedMedia.FilesTab;
            Assert.False(Named<Grid>(view, "MediaStorageCustomRange").IsEffectivelyVisible || tab.IsCustomRange);

            tab.SelectedTime = tab.TimeOptions.Single(o => o.Range == SharedMediaTimeRange.Custom);
            HeadlessPump.Run();
            Assert.True(Named<Grid>(view, "MediaStorageCustomRange").IsEffectivelyVisible);
            CalendarDatePicker from = Named<CalendarDatePicker>(view, "MediaStorageCustomFrom", visibleOnly: true);
            _ = Named<CalendarDatePicker>(view, "MediaStorageCustomTo", visibleOnly: true);

            DateTime pdfDay = TimeZoneInfo.ConvertTime(vm.MessageTimeline.SharedMedia.Files[0].CreatedAtUtc, time.LocalTimeZone).Date;
            tab.CustomFrom = pdfDay.AddDays(1);
            HeadlessPump.Run();
            Assert.Contains(Texts(view), t => t == vm.L.MediaStorageNoMatchesText);
            Assert.DoesNotContain(Texts(view), t => t == PdfName);

            from.SelectedDate = pdfDay;
            HeadlessPump.Run();
            Assert.Equal(pdfDay, tab.CustomFrom);
            Assert.Contains(Texts(view), t => t == PdfName);
        });

    [Fact]
    public async Task SenderFilterButton_ShowsTheSelectedSenderLabel()
        => await RunAsync((vm, view, time) =>
        {
            vm.Room.DetailsDrawer.OpenFilesCommand.Execute(null);
            HeadlessPump.Run();
            SharedMediaTabViewModel tab = vm.MessageTimeline.SharedMedia.FilesTab;
            SharedMediaSenderOption sender = tab.SenderOptions.First(o => o.SenderId is not null);

            Button open = Named<Button>(view, "MediaStorageSenderFilter", visibleOnly: true);
            open.Flyout!.ShowAt(open);
            HeadlessPump.Run();
            Assert.Equal(
                tab.VisibleSenderOptions.Select(o => o.Label),
                ((Control)((Flyout)open.Flyout).Content!).GetVisualDescendants().OfType<Button>()
                    .Where(b => b.DataContext is SharedMediaSenderOption)
                    .Select(b => AutomationTree.Peer(b).GetName()));
            open.Flyout.Hide();

            tab.SelectedSender = sender;
            HeadlessPump.Run();

            Assert.NotEmpty(tab.Groups);
            Assert.Equal(
                tab.Groups.SelectMany(g => g.Items).Select(i => i.FileName),
                view.GetVisualDescendants().OfType<Button>()
                    .Where(b => b.DataContext is SharedMediaEntryViewModel item && b.Command == item.DownloadCommand && b.IsEffectivelyVisible && b.GetVisualDescendants().Any(c => c is FileTypeBadgeControl))
                    .Select(b => AutomationTree.Peer(b).GetName()));

            Button button = Named<Button>(view, "MediaStorageSenderFilter", visibleOnly: true);
            Assert.Contains(button.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible && t.Text == sender.Label);
        });

    private static T Named<T>(Control root, string name, bool visibleOnly = false)
        where T : Control
        => root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name && (!visibleOnly || c.IsEffectivelyVisible));

    private static List<string?> Texts(Control root)
        => [.. root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text)];

    private static Task RunAsync(Action<WorkspaceViewModel, ConversationDetailsView, FakeTimeProvider> body)
        => RunAsync((vm, view, time) =>
        {
            body(vm, view, time);
            return Task.CompletedTask;
        });

    private static async Task RunAsync(Func<WorkspaceViewModel, ConversationDetailsView, FakeTimeProvider, Task> body, InMemoryFilePickerService? picker = null)
    {
        HeadlessUnitTestSession session = SharedHeadlessSession.Instance;
        _ = await session.Dispatch(
            async () =>
            {
                FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero));
                ShowcaseWorkspaceSession showcase = new(time);
                await using (showcase.ConfigureAwait(true))
                {
                    WorkspaceViewModel vm = new(showcase, new SynchronousUIDispatcher(), new LocalizationService(), picker ?? new InMemoryFilePickerService(), time);
                    await using (vm.ConfigureAwait(true))
                    {
                        await vm.InitializeAsync().ConfigureAwait(true);
                        await vm.SelectRoomAsync(s_room).ConfigureAwait(true);
                        ConversationDetailsView view = new() { DataContext = vm, Width = DetailsPaneWidths.Panel };
                        Window window = HeadlessWindows.Track(new Window { Width = DetailsPaneWidths.Panel, Height = 1200, Content = view });
                        window.Show();
                        try
                        {
                            HeadlessPump.Run();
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
}
