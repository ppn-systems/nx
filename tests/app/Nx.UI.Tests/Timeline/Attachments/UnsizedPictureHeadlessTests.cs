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
using Avalonia.VisualTree;
using NSubstitute;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Controls.Messages;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using SkiaSharp;
using Xunit;

namespace Nx.UI.Tests.Timeline.Attachments;

/// <summary>A photo of unknown size stands in a tile of one shape, so nothing below or above it moves.</summary>
[Collection("Headless")]
public sealed class UnsizedPictureHeadlessTests
{
    private static readonly Guid s_picture = Guid.Parse("01930000-0000-7000-8000-00000000fa01");

    [Theory]
    [InlineData(true, false, 800, 500)]
    [InlineData(true, false, 400, 900)]
    [InlineData(true, true, 800, 500)]
    [InlineData(false, false, 400, 900)]
    [InlineData(false, true, 800, 500)]
    public Task TheRow_KeepsItsHeight_WhenThePictureArrives(bool compact, bool quoted, int width, int height)
        => RunAsync(compact, quoted, async (host, download, session) =>
        {
            (double rowHeight, double below) = Measure(host);
            Button placeholder = Placeholder(host);
            Assert.True(placeholder.IsEffectivelyVisible);
            Assert.False(Part<Control>(host, "PictureTileFailed").IsEffectivelyVisible);
            PictureTile tile = Part<PictureTile>(host, "PictureTileFrame");
            Assert.Equal(tile.Bounds.Width * 0.75, tile.Bounds.Height, 1.0);

            download.SetResult(Png(width, height));
            await WaitAsync(host, () => Picture(host)?.Source is not null).ConfigureAwait(true);

            // Asked again: the row drops and builds its parts when its message is replaced.
            Assert.False(Placeholder(host).IsEffectivelyVisible);
            (double after, double belowAfter) = Measure(host);
            Assert.Equal(rowHeight, after, 0.5);
            Assert.Equal(below, belowAfter, 0.5);
            // The whole picture, inside the tile.
            Image picture = Picture(host)!;
            Assert.InRange(picture.Bounds.Width, 1, tile.Bounds.Width + 0.5);
            Assert.InRange(picture.Bounds.Height, 1, tile.Bounds.Height + 0.5);
            Assert.Equal((double)width / height, picture.Bounds.Width / picture.Bounds.Height, 0.02);
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task AFailedDownload_KeepsTheHeight_SaysSo_AndTriesAgain(bool compact)
        => RunAsync(compact, quoted: false, async (host, download, session) =>
        {
            (double rowHeight, double below) = Measure(host);
            TaskCompletionSource<byte[]?> again = new();
            _ = session.Objects.DownloadObjectBytesAsync(s_picture, Arg.Any<CancellationToken>()).Returns(again.Task);

            download.SetResult(null);
            await WaitAsync(host, () => Part<Control>(host, "PictureTileFailed").IsEffectivelyVisible).ConfigureAwait(true);

            Assert.True(Part<TextBlock>(host, "PictureTileRetry").IsEffectivelyVisible);
            (double failed, double belowFailed) = Measure(host);
            Assert.Equal(rowHeight, failed, 0.5);
            Assert.Equal(below, belowFailed, 0.5);

            Button placeholder = Placeholder(host);
            placeholder.Command!.Execute(placeholder.CommandParameter);
            again.SetResult(Png(800, 500));
            // The row is built again with the bytes; its controls follow on the next passes.
            await WaitAsync(host, () => host.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()
                .Any(static e => e.AttachmentImageBytes is { Length: > 0 })).ConfigureAwait(true);
            _ = Measure(host);
            await WaitAsync(host, () => Picture(host)?.Source is not null).ConfigureAwait(true);
            Assert.False(Placeholder(host).IsEffectivelyVisible);

            (double loaded, _) = Measure(host);
            Assert.Equal(rowHeight, loaded, 0.5);
        });

    // A picture that was let go comes back with the size from its header; its tile stays.
    [Fact]
    public async Task ARowBuiltAgainWithASize_KeepsItsTile()
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                ChatAttachmentPreview unsized = ChatAttachmentPreview.Create(s_picture, "a.png", "image/png", 2048);
                MessageEntryViewModel first = TimelineRowFactory.Create(unsized);
                MessageEntryViewModel again = new(
                    first.Model with { Message = first.Model.Message with { Attachment = unsized with { ImageWidth = 800, ImageHeight = 500 } } },
                    first.Card,
                    Substitute.For<ViewModels.Workspace.Timeline.Abstractions.IMessageRowActions>());
                MessageEntryViewModel sized = TimelineRowFactory.Create(unsized with { ImageWidth = 800, ImageHeight = 500 });

                Assert.True(first.HasFixedPictureTile);
                Assert.True(again.HasFixedPictureTile);
                Assert.False(sized.HasFixedPictureTile);
                return Task.FromResult(true);
            },
            CancellationToken.None).ConfigureAwait(true);

    private static Task RunAsync(bool compact, bool quoted, Func<ConversationViewHost, TaskCompletionSource<byte[]?>, IWorkspaceSession, Task> body)
    {
        TaskCompletionSource<byte[]?> download = new();
        EmptyListSession server = new();
        ConversationRoomItem room = EmptyListSession.Chat();
        server.Served(room);
        _ = server.Session.LoadMessagesAsync(room.RoomId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>(Messages(room.RoomId, quoted)));
        // Nothing of it is on the device.
        _ = server.Session.Objects.TryReadCachedObjectBytesAsync(s_picture).Returns(Task.FromResult<byte[]?>(null));
        _ = server.Session.Objects.DownloadObjectBytesAsync(s_picture, Arg.Any<CancellationToken>()).Returns(download.Task);
        return ConversationViewHost.RunAsync(
            async () =>
            {
                // Downloads end on the pool, so what they bring is posted to the headless UI thread.
                WorkspaceViewModel workspace = new(server.Session, PhoneRoom.UIThreadDispatcher(), new LocalizationService(), new FakeFilePickerService());
                workspace.SetCompactLayout(compact);
                await workspace.InitializeAsync().ConfigureAwait(true);
                await workspace.SelectRoomAsync(room.RoomId).ConfigureAwait(true);
                return workspace;
            },
            async host =>
            {
                PhoneRoom.AddTheme(host.Window);
                host.Pump();
                // At the newest, where the photo is.
                host.Workspace.MessageTimeline.ScrollToBottomCommand.Execute(null);
                host.Pump();
                await body(host, download, server.Session).ConfigureAwait(true);
            },
            compact ? 390 : 900);
    }

    private static List<ChatMessageItem> Messages(Guid room, bool quoted)
        =>
        [
            .. Enumerable.Range(1, 12).Select(i => new ChatMessageItem
            {
                MessageId = Guid.Parse($"01930000-0000-7000-8000-00000000f{i:D3}"),
                RoomId = room,
                RoomSeq = i,
                SenderId = Guid.Parse("01930000-0000-7000-8000-0000000000a3"),
                SenderName = "An",
                Body = i == 11 ? string.Empty : "Chào cả nhà",
                CreatedAtUtc = new DateTimeOffset(2026, 12, 23, 1, i, 0, TimeSpan.Zero),
                QuoteReply = quoted && i == 11 ? new QuoteReplyPreview(Guid.Parse("01930000-0000-7000-8000-00000000f001"), "Bình", "Gửi ảnh giúp mình nhé") : null,
                Attachment = i == 11 ? ChatAttachmentPreview.Create(s_picture, "anh.png", "image/png", 2048) : null,
            }),
        ];

    private static T Part<T>(ConversationViewHost host, string name)
        where T : Control
        => host.Find<T>(name);

    private static Button Placeholder(ConversationViewHost host) => Part<Button>(host, "PictureTilePlaceholder");

    // Null until the tile first shows a picture: a button that is hidden has not built its content.
    private static ThumbnailImage? Picture(ConversationViewHost host)
        => Part<PictureTile>(host, "PictureTileFrame").GetVisualDescendants().OfType<ThumbnailImage>().SingleOrDefault();

    // The height of the photo's row, and where the message after it stands in the window.
    private static (double Height, double Below) Measure(ConversationViewHost host)
    {
        host.Pump();
        ListBoxItem[] rows = [.. host.Find<MessageListView>("Messages").GetVisualDescendants().OfType<ListBoxItem>()
            .Where(static r => r.DataContext is MessageEntryViewModel)
            .OrderBy(static r => r.Bounds.Y)];
        ListBoxItem photo = rows.Single(static r => ((MessageEntryViewModel)r.DataContext!).HasAttachment);
        return (photo.Bounds.Height, rows[^1].TranslatePoint(default, host.Window)!.Value.Y);
    }

    private static async Task WaitAsync(ConversationViewHost host, Func<bool> done)
    {
        using CancellationTokenSource bound = new(TimeSpan.FromSeconds(30));
        while (!done())
        {
            await Task.Delay(5, bound.Token).ConfigureAwait(true);
            host.Pump();
        }
    }

    private static byte[] Png(int width, int height)
    {
        using SKBitmap bitmap = new(width, height);
        bitmap.Erase(SKColors.SteelBlue);
        using MemoryStream stream = new();
        _ = bitmap.Encode(stream, SKEncodedImageFormat.Png, 100);
        return stream.ToArray();
    }
}
