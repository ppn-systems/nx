// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Controls.Messages;
using Nx.UI.Components.Views.Details;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Composer;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Nx.UI.ViewModels.Workspace.Timeline.Abstractions;
using NSubstitute;
using Nx.UI.ViewModels.Workspace.Timeline.Attachments;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.Attachments;

[Collection("Headless")]
public sealed class UndecodableImageTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-000000001001");

    private static byte[] Junk() => [1, 2, 3, 4, 5, 6, 7, 8];

    [Fact]
    public Task Thumbnail_ReportsBytesThatCannotBeDecoded_AndDropsTheEarlierPicture()
        => OnUiAsync(async () =>
        {
            List<byte[]> reported = [];
            ThumbnailImage image = new() { DecodeFailedCommand = new RelayCommand<byte[]>(b => reported.Add(b!)) };
            Window window = Show(image);
            try
            {
                image.Bytes = Png(8, 8);
                await WaitAsync(() => image.Source is not null).ConfigureAwait(true);
                Assert.Empty(reported);

                byte[] junk = Junk();
                image.Bytes = junk;
                await WaitAsync(() => reported.Count > 0).ConfigureAwait(true);

                Assert.Same(junk, Assert.Single(reported));
                Assert.Null(image.Source);
                Assert.True(UndecodableImages.Contains(junk));
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Thumbnail_SupersededDecode_IsNoFailure_AndKnownFailuresAreNotDecodedAgain()
        => OnUiAsync(async () =>
        {
            List<byte[]> reported = [];
            ThumbnailImage image = new() { DecodeFailedCommand = new RelayCommand<byte[]>(b => reported.Add(b!)) };
            Window window = Show(image);
            try
            {
                // Replaced before the dispatcher runs again, as when a control is recycled.
                image.Bytes = Junk();
                image.Bytes = Png(8, 8);
                await WaitAsync(() => image.Source is not null).ConfigureAwait(true);
                Assert.Empty(reported);

                // A picture recorded as failed stays failed: a second decode would have shown it.
                byte[] known = Png(9, 9);
                UndecodableImages.Add(known);
                image.Bytes = known;
                await WaitAsync(() => reported.Count > 0).ConfigureAwait(true);
                Assert.Null(image.Source);
            }
            finally
            {
                window.Close();
            }
        });

    // A picture of known size goes back to its file card; one of unknown size keeps its tile, and so its height.
    [Theory]
    [InlineData(400, 300, false)]
    [InlineData(0, 0, true)]
    public async Task Row_WithUndecodableImage_HasNoPreview_AndOpensAsAFile(int width, int height, bool keepsTile)
    {
        byte[] junk = Junk();
        IMessageRowActions actions = Substitute.For<IMessageRowActions>();
        MessageEntryViewModel row = TimelineRowFactory.Create(Attachment(junk) with { ImageWidth = width, ImageHeight = height }, actions: actions);
        Assert.True(row.ShowRenderedImagePreview);
        List<string?> changed = [];
        row.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        UndecodableImages.Add(junk);
        row.ImageDecodeFailedCommand.Execute(junk);
        await row.PrimaryAttachmentCardActionCommand.ExecuteAsync(null).ConfigureAwait(true);

        Assert.False(row.ShowRenderedImagePreview);
        Assert.Equal(keepsTile, row.ShowAttachmentPreviewArea);
        Assert.Contains(nameof(row.ShowAttachmentPreviewArea), changed);
        await actions.Received(1).OpenAsync(row).ConfigureAwait(true);
        actions.DidNotReceive().OpenImagePreview(row);

        // A rebuilt row over the same bytes starts as a file; new bytes for the object start clean.
        Assert.False(TimelineRowFactory.Create(Attachment(junk)).ShowRenderedImagePreview);
        Assert.True(TimelineRowFactory.Create(Attachment(Junk())).ShowRenderedImagePreview);
    }

    [Fact]
    public Task TimelineCard_HidesThePreviewOfAnUndecodableImage_AndKeepsNameAndSize()
        => OnUiAsync(async () =>
        {
            MessageEntryViewModel row = TimelineRowFactory.Create(Attachment(Junk()));
            AttachmentPreviewControl control = new() { DataContext = row };
            Window window = Show(control);
            try
            {
                await WaitAsync(() => !row.ShowRenderedImagePreview).ConfigureAwait(true);
                Assert.Contains(Texts(control), t => t == "hong.png");
                Assert.Contains(Texts(control), t => t == "1 KB");
                Assert.DoesNotContain(control.GetVisualDescendants().OfType<ThumbnailImage>(), i => i.IsEffectivelyVisible);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Composer_ShowsAnUndecodableImageAsAFile()
        => WithWorkspaceAsync(async (vm, picker) =>
        {
            ConversationTimelineView view = new() { DataContext = vm };
            Window window = Show(view);
            try
            {
                picker.NextImages.Add(Picked("hong.png", Junk()));
                await vm.MessageComposer.Attachments.PickAndSendImageCommand.ExecuteAsync(null).ConfigureAwait(true);
                PendingAttachmentItemViewModel item = Assert.Single(vm.MessageComposer.Attachments.PendingAttachments);

                await WaitAsync(() => Texts(view).Contains("hong.png")).ConfigureAwait(true);

                Assert.True(item.IsUndecodable);
                Assert.False(item.HasThumbnail);
                Assert.Contains(item.Preview.FileSizeLabel, Texts(view));
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task SharedMedia_ShowsAnUndecodableImageAsAFile_ThatOpensAndCopiesAsOne()
        => WithWorkspaceAsync(async (vm, picker) =>
        {
            picker.NextImages.Add(Picked("hong.png", Junk()));
            await vm.MessageComposer.Attachments.PickAndSendImageCommand.ExecuteAsync(null).ConfigureAwait(true);
            await vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);
            ConversationDetailsView view = new() { DataContext = vm, Width = DetailsPaneWidths.Panel };
            Window window = Show(view);
            try
            {
                vm.Room.DetailsDrawer.OpenPhotosVideosCommand.Execute(null);
                vm.MessageTimeline.SharedMedia.Rebuild(s_room);
                await WaitAsync(() => Texts(view).Contains("hong.png")).ConfigureAwait(true);

                SharedMediaEntryViewModel entry = view.GetVisualDescendants().OfType<Control>()
                    .Select(c => c.DataContext).OfType<SharedMediaEntryViewModel>().First(e => e.FileName == "hong.png");
                Assert.True(entry.IsUndecodable);
                Assert.False(entry.HasThumbnail);
                Assert.False(entry.ShowImagePlaceholder);
                Assert.False(entry.CanCopy);
                Assert.True(entry.CanSaveToDevice);
                Assert.Contains(entry.SizeLabel, Texts(view));
            }
            finally
            {
                window.Close();
            }
        });

    private static ChatAttachmentPreview Attachment(byte[] bytes) => new()
    {
        ObjectId = Guid.CreateVersion7(),
        FileName = "hong.png",
        FileSizeLabel = "1 KB",
        PreviewTitle = "hong.png",
        PreviewSummary = "1 KB",
        ImageBytes = bytes,
    };

    private static PickedMediaFile Picked(string name, byte[] data) => new()
    {
        FileName = name,
        ContentType = "image/png",
        Data = data,
    };

    private static List<string> Texts(Control root)
        => [.. root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? string.Empty)];

    private static Window Show(Control content)
    {
        Window window = HeadlessWindows.Track(new Window { Width = 900, Height = 1200, Content = content });
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        while (true)
        {
            Dispatcher.UIThread.RunJobs();
            if (condition())
            {
                return;
            }

            await Task.Delay(10, timeout.Token).ConfigureAwait(true);
        }
    }

    private static async Task OnUiAsync(Func<Task> body)
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                await body().ConfigureAwait(true);
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    private static Task WithWorkspaceAsync(Func<WorkspaceViewModel, FakeFilePickerService, Task> body)
        => OnUiAsync(async () =>
        {
            FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 20, 3, 0, 0, TimeSpan.Zero));
            FakeFilePickerService picker = new();
            FakeWorkspaceSession fake = new(time);
            await using (fake.ConfigureAwait(true))
            {
                WorkspaceViewModel vm = new(fake, new FakeSynchronousUIDispatcher(), new LocalizationService(), picker, time);
                await using (vm.ConfigureAwait(true))
                {
                    await vm.InitializeAsync().ConfigureAwait(true);
                    await vm.SelectRoomAsync(s_room).ConfigureAwait(true);
                    await body(vm, picker).ConfigureAwait(true);
                }
            }
        });

    private static byte[] Png(int width, int height)
    {
        using WriteableBitmap bitmap = new(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using MemoryStream ms = new();
        bitmap.Save(ms, new PngBitmapEncoderOptions());
        return ms.ToArray();
    }
}
