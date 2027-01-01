// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Controls.Messages;
using Nx.UI.Components.Media;
using Nx.UI.Components.Views.SharedMedia;
using Nx.UI.Components.Views.Shell;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Timeline;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Nx.UI.ViewModels.Workspace.Timeline.Abstractions;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.SharedMedia;

/// <summary>What the views do with a picture: tell its row, keep its place, decode it once.</summary>
[Collection("Headless")]
public sealed class PictureViewHeadlessTests
{
    [Fact]
    public Task AnAttachmentCard_TellsItsRow_WhenThePictureComesOnScreenAndWhenItLeaves()
        => OnUiAsync(async () =>
        {
            IMessageRowActions actions = Substitute.For<IMessageRowActions>();
            MessageEntryViewModel row = TimelineRowFactory.Create(Attachment(Png(40, 30)), actions: actions);
            AttachmentPreviewControl control = new() { DataContext = row };
            StackPanel panel = new() { Children = { control, new Border { Height = 3000 } } };
            ScrollViewer scroller = new() { Content = panel };
            Window window = Show(scroller);
            try
            {
                int Told(bool onScreen) => actions.ReceivedCalls().Count(c =>
                    c.GetMethodInfo().Name == nameof(IMessageRowActions.PictureOnScreen) && Equals(c.GetArguments()[1], onScreen));
                await WaitAsync(() => Told(true) == 1).ConfigureAwait(true);
                Assert.Equal(0, Told(false));

                scroller.Offset = new Vector(0, 2000);
                await WaitAsync(() => Told(false) == 1).ConfigureAwait(true);

                scroller.Offset = default;
                await WaitAsync(() => Told(true) == 2).ConfigureAwait(true);

                _ = panel.Children.Remove(control);
                await WaitAsync(() => Told(false) == 2).ConfigureAwait(true);
            }
            finally
            {
                window.Close();
            }
        });

    // A row that lets its picture go is built again with the size from the header and the same card: it keeps the
    // size it had, also the fixed tile of a picture whose size was not known.
    [Theory]
    [InlineData(400, 300)]
    [InlineData(0, 0)]
    public Task AnAttachmentCardWithoutItsBytes_KeepsTheSizeOfThePicture(int width, int height)
        => OnUiAsync(async () =>
        {
            ChatAttachmentPreview held = Attachment(Png(400, 300)) with { ImageWidth = width, ImageHeight = height };
            ChatAttachmentPreview gone = held with { ImageBytes = null, ImageWidth = 400, ImageHeight = 300 };
            MessageEntryViewModel first = TimelineRowFactory.Create(held);
            MessageEntryViewModel again = new(
                first.Model with { Message = first.Model.Message with { Attachment = gone } },
                first.Card,
                Substitute.For<IMessageRowActions>());
            AttachmentPreviewControl with = new() { DataContext = first };
            AttachmentPreviewControl without = new() { DataContext = again };
            Window window = Show(new StackPanel { Children = { with, without } });
            try
            {
                static ThumbnailImage Picture(Control card) => card.GetVisualDescendants().OfType<ThumbnailImage>().Single();
                await WaitAsync(() => Picture(with).Source is not null).ConfigureAwait(true);

                Assert.True(Picture(with).Bounds.Height > 0);
                Assert.Equal(Picture(with).Bounds.Size, Picture(without).Bounds.Size);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task APictureDecodedBefore_ShowsAtOnce_WithoutItsBytes()
        => OnUiAsync(async () =>
        {
            Guid objectId = Guid.CreateVersion7();
            ThumbnailImage first = new() { ObjectId = objectId, Bytes = Png(400, 300) };
            StackPanel panel = new() { Children = { first } };
            Window window = Show(panel);
            try
            {
                await WaitAsync(() => first.Source is not null).ConfigureAwait(true);

                ThumbnailImage second = new() { ObjectId = objectId, SourceWidth = 400, SourceHeight = 300 };
                panel.Children.Add(second);

                Assert.Same(first.Source, second.Source);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task AnAvatarShownBefore_IsNotDecodedAgain_AndShowsAtOnce()
        => OnUiAsync(async () =>
        {
            byte[] a = Png(64, 64);
            byte[] b = Png(65, 65);
            int decodes = 0;
            Bitmap Decode(Stream stream, int? width)
            {
                _ = Interlocked.Increment(ref decodes);
                return width is { } w ? Bitmap.DecodeToWidth(stream, w) : new Bitmap(stream);
            }

            AvatarBadgeControl avatar = new() { Codec = Decode };
            Window window = Show(avatar);
            try
            {
                avatar.ImageBytes = a;
                await WaitAsync(() => avatar.HasAvatarImage).ConfigureAwait(true);
                avatar.ImageBytes = b;
                await WaitAsync(() => avatar.HasAvatarImage).ConfigureAwait(true);

                avatar.ImageBytes = a;

                Assert.True(avatar.HasAvatarImage);
                AvatarBadgeControl other = new() { Codec = Decode, ImageBytes = a };
                Assert.True(other.HasAvatarImage);
                Assert.Equal(2, decodes);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task TheViewer_DecodesOffTheUiThread_OnlyTheShownAndItsNeighbours_AndDropsAStaleAnswer()
        => OnUiAsync(async () =>
        {
            byte[][] pictures = [Png(10, 10), Png(20, 20), Png(30, 30), Png(40, 40), Png(50, 50)];
            ConcurrentQueue<byte[]> decoded = new();
            using ManualResetEventSlim release = new();
            PhotoViewerViewModel viewer = Viewer();
            PhotoViewerView view = new()
            {
                DataContext = viewer,
                Decoder = bytes =>
                {
                    decoded.Enqueue(bytes);
                    // The first picture is held back until another one is shown.
                    if (ReferenceEquals(bytes, pictures[0]))
                    {
                        _ = release.Wait(TimeSpan.FromSeconds(30));
                    }

                    return ThumbnailDecoder.TryDecodeFull(bytes);
                },
            };
            Window window = Show(view);
            try
            {
                List<PhotoFilmstripItemViewModel> photos = [.. pictures.Select(bytes => Photo(viewer, bytes))];
                Image image = view.FindControl<Image>("ViewerImage")!;
                int Decodes(int i) => decoded.Count(d => ReferenceEquals(d, pictures[i]));
                int Width() => image.Source is Bitmap bitmap ? bitmap.PixelSize.Width : 0;
                // The decoder is counted as it starts. The picture is ready when the view holds its answer.
                bool Ready(int i) => DecodedOf(view).ContainsKey(pictures[i]);

                viewer.Open("phòng", photos, photos[0].MessageId);
                await WaitAsync(() => Decodes(0) == 1 && Decodes(1) == 1).ConfigureAwait(true);
                Assert.Null(image.Source);

                viewer.SelectPhotoById(photos[3].MessageId);
                await WaitAsync(() => Width() == 40).ConfigureAwait(true);
                release.Set();
                await WaitAsync(() => Decodes(2) == 1 && Decodes(4) == 1 && Ready(4)).ConfigureAwait(true);
                Assert.Equal(40, Width());

                // A neighbour is ready when it is asked for.
                viewer.NextPhotoCommand.Execute(null);
                Assert.Equal(50, Width());
                Assert.Equal(1, Decodes(4));

                // Two away, the first one was let go: it is decoded again.
                viewer.SelectPhotoById(photos[0].MessageId);
                // The width alone can come from the first decode answering late, before the second one has started.
                await WaitAsync(() => Width() == 10 && Decodes(0) == 2).ConfigureAwait(true);

                // One that was ready and is now far away was let go too.
                viewer.SelectPhotoById(photos[3].MessageId);
                await WaitAsync(() => Width() == 40).ConfigureAwait(true);
                Assert.Equal(2, Decodes(3));
            }
            finally
            {
                release.Set();
                window.Close();
            }
        });

    [Fact]
    public Task AViewerTakenOffTheScreen_KeepsNoAnswerThatComesLate()
        => OnUiAsync(async () =>
        {
            byte[] picture = Png(10, 10);
            int decodes = 0;
            using ManualResetEventSlim release = new();
            TaskCompletionSource answered = new();
            PhotoViewerViewModel viewer = Viewer();
            PhotoViewerView view = new()
            {
                DataContext = viewer,
                Decoder = bytes =>
                {
                    _ = Interlocked.Increment(ref decodes);
                    _ = release.Wait(TimeSpan.FromSeconds(30));
                    Bitmap? bitmap = ThumbnailDecoder.TryDecodeFull(bytes);
                    answered.SetResult();
                    return bitmap;
                },
            };
            Window window = Show(view);
            try
            {
                PhotoFilmstripItemViewModel photo = Photo(viewer, picture);
                Image image = view.FindControl<Image>("ViewerImage")!;
                viewer.Open("phòng", [photo], photo.MessageId);
                await WaitAsync(() => decodes == 1).ConfigureAwait(true);

                window.Content = null;
                release.Set();
                await answered.Task.ConfigureAwait(true);
                for (int i = 0; i < 20; i++)
                {
                    Dispatcher.UIThread.RunJobs();
                    await Task.Delay(10).ConfigureAwait(true);
                }

                Assert.Null(image.Source);
                Assert.Equal(1, decodes);
            }
            finally
            {
                release.Set();
                window.Close();
            }
        });

    [Fact]
    public Task TheFilmstrip_ReadsItsTilesFromTheDevice_AndKeepsNoBytes()
        => OnUiAsync(async () =>
        {
            byte[] picture = Png(200, 100);
            int reads = 0;
            int downloads = 0;
            PhotoViewerViewModel viewer = new(
                new LocalizationService(),
                _ =>
                {
                    downloads++;
                    return Task.FromResult<byte[]?>(null);
                },
                _ =>
                {
                    reads++;
                    return Task.FromResult<byte[]?>([.. picture]);
                },
                _ => Task.FromResult<(int Count, bool LikedByMe)?>(null),
                _ => { },
                _ => Task.CompletedTask,
                _ => Task.CompletedTask);
            PhotoViewerView view = new() { DataContext = viewer };
            Window window = Show(view);
            try
            {
                List<PhotoFilmstripItemViewModel> photos = [.. Enumerable.Range(0, 6).Select(_ => Photo(viewer, null))];
                viewer.Open("phòng", photos, photos[5].MessageId);
                ThumbnailImage Tile(PhotoFilmstripItemViewModel photo)
                    => view.GetVisualDescendants().OfType<ThumbnailImage>().Single(t => ReferenceEquals(t.DataContext, photo));

                await WaitAsync(() => photos.All(static p => p.HasThumbnail)).ConfigureAwait(true);

                Assert.False(photos[0].HasImageBytes);
                Assert.True(Tile(photos[0]).IsVisible);
                Bitmap thumbnail = Assert.IsType<Bitmap>(Tile(photos[0]).Source, exactMatch: false);
                Assert.Equal(76, thumbnail.PixelSize.Height);
                Assert.Equal(1, downloads);

                viewer.CloseCommand.Execute(null);
                await WaitAsync(() => !view.GetVisualDescendants().OfType<ThumbnailImage>().Any()).ConfigureAwait(true);
                Assert.Empty(viewer.AllPhotos);
                Assert.True(reads >= 6);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task TheShellView_SaysHowTheDecodedPicturesAreEmptied()
        => OnUiAsync(async () =>
        {
            AppShellViewModel shell = FakeWorkspaceShell.Create(new FakeSynchronousUIDispatcher(), startInWorkspace: false);
            await using (shell.ConfigureAwait(true))
            {
                _ = new AppShellView { DataContext = shell };
                ThumbnailKey key = new(Guid.CreateVersion7(), 10);
                using WriteableBitmap bitmap = new(new PixelSize(10, 10), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
                ThumbnailCache.Shared.Add(key, bitmap, ThumbnailCache.Shared.Generation);

                shell.ForgetDecodedPictures!.Invoke(false);

                Assert.False(ThumbnailCache.Shared.TryGet(key, out _));
            }
        });

    [Fact]
    public Task DecodesRunningWhenTheCacheIsEmptied_ShowTheirPicture_AndStoreNothing()
        => OnUiAsync(async () =>
        {
            using ManualResetEventSlim gate = new();
            using SemaphoreSlim entered = new(0);
            Bitmap Held(Stream stream, int? width)
            {
                _ = entered.Release();
                _ = gate.Wait(TimeSpan.FromSeconds(30));
                return width is { } w ? Bitmap.DecodeToWidth(stream, w) : new Bitmap(stream);
            }

            ThumbnailImage row = new() { Codec = Held, ObjectId = Guid.CreateVersion7(), DecodeWidth = 50, Width = 50, Height = 50 };
            ThumbnailImage tile = new() { Codec = Held, ObjectId = Guid.CreateVersion7(), DecodeWidth = 50, Width = 50, Height = 50, IsNear = true };
            AvatarBadgeControl avatar = new() { Codec = Held, AvatarSize = 40 };
            Window window = Show(new StackPanel { Children = { row, tile, avatar } });
            try
            {
                ThumbnailCache.Shared.Clear();
                row.Bytes = Png(60, 60);
                tile.ReadBytes = _ => Task.FromResult<byte[]?>(Png(60, 60));
                avatar.ImageBytes = Png(60, 60);
                await WaitAsync(() => entered.CurrentCount == 3).ConfigureAwait(true);

                ThumbnailCache.Shared.Clear();
                gate.Set();
                await WaitAsync(() => row.Source is not null && tile.Source is not null && avatar.HasAvatarImage).ConfigureAwait(true);

                Assert.Equal(0, ThumbnailCache.Shared.Count);
            }
            finally
            {
                gate.Set();
                window.Close();
            }
        });

    [Fact]
    public Task ALockedCache_StoresNothing_UntilItIsEmptiedAgain()
        => OnUiAsync(() =>
        {
            ThumbnailCache cache = new();
            ThumbnailKey key = new(Guid.CreateVersion7(), 10);
            using WriteableBitmap bitmap = new(new PixelSize(10, 10), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            cache.Clear(refuseUntilNextClear: true);
            cache.Add(key, bitmap, cache.Generation);
            Assert.Equal(0, cache.Count);

            cache.Clear();
            cache.Add(key, bitmap, cache.Generation);
            Assert.Equal(1, cache.Count);
            return Task.CompletedTask;
        });

    [Fact]
    public Task ATileNoLongerNearWhenItsReadAnswers_DecodesNothing()
        => OnUiAsync(async () =>
        {
            TaskCompletionSource<byte[]?> read = new();
            int decodes = 0;
            ThumbnailImage tile = new()
            {
                DecodeWidth = 50,
                Width = 50,
                Height = 50,
                IsNear = true,
                Codec = (stream, width) =>
                {
                    _ = Interlocked.Increment(ref decodes);
                    return new Bitmap(stream);
                },
            };
            Window window = Show(tile);
            try
            {
                tile.ReadBytes = _ => read.Task;
                tile.IsNear = false;
                read.SetResult(Png(60, 60));
                for (int i = 0; i < 20; i++)
                {
                    Dispatcher.UIThread.RunJobs();
                    await Task.Delay(5).ConfigureAwait(true);
                }

                Assert.Equal(0, decodes);
                Assert.Null(tile.Source);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task TheViewersReads_RunFourAtATime_TilesAndNeighboursTogether()
        => OnUiAsync(async () =>
        {
            TaskCompletionSource<byte[]?> read = new();
            int reads = 0;
            PhotoViewerViewModel viewer = new(
                new LocalizationService(),
                _ => Task.FromResult<byte[]?>(null),
                _ =>
                {
                    reads++;
                    return read.Task;
                },
                _ => Task.FromResult<(int Count, bool LikedByMe)?>(null),
                _ => { },
                _ => Task.CompletedTask,
                _ => Task.CompletedTask);
            List<PhotoFilmstripItemViewModel> photos = [.. Enumerable.Range(0, 8).Select(_ => Photo(viewer, null))];
            viewer.Open("phòng", photos, photos[7].MessageId);
            Assert.Equal(1, reads);

            List<Task<byte[]?>> tiles = [.. photos.Take(5).Select(p => p.ReadBytes!(CancellationToken.None))];
            Assert.Equal(4, reads);
            viewer.SelectPhotoById(photos[6].MessageId);
            Assert.Equal(4, reads);

            read.SetResult(null);
            await WaitAsync(() => tiles.All(static t => t.IsCompleted)).ConfigureAwait(true);
            Assert.True(reads > 4);
        });

    [Fact]
    public Task TheFilmstrip_ReadsOnlyTheTilesOnScreenAndAFewBeside_AlsoAfterAScroll()
        => OnUiAsync(async () =>
        {
            byte[] picture = Png(100, 100);
            List<Guid> read = [];
            PhotoViewerViewModel viewer = new(
                new LocalizationService(),
                _ => Task.FromResult<byte[]?>(null),
                photo =>
                {
                    read.Add(photo.MessageId);
                    return Task.FromResult<byte[]?>([.. picture]);
                },
                _ => Task.FromResult<(int Count, bool LikedByMe)?>(null),
                _ => { },
                _ => Task.CompletedTask,
                _ => Task.CompletedTask);
            PhotoViewerView view = new() { DataContext = viewer };
            Window window = Show(view);
            try
            {
                List<PhotoFilmstripItemViewModel> photos = [.. Enumerable.Range(0, 200).Select(_ => Photo(viewer, null))];
                viewer.Open("phòng", photos, photos[0].MessageId);
                await WaitAsync(() => photos[0].HasThumbnail).ConfigureAwait(true);
                ScrollViewer strip = view.GetVisualDescendants().OfType<ScrollViewer>().Single(s => s.Name == "FilmstripScroller");
                Assert.True(read.Count < 100, $"{read.Count} reads");
                Assert.False(photos[^1].HasThumbnail);

                strip.Offset = new Vector(0, strip.Extent.Height);
                await WaitAsync(() => photos[^1].HasThumbnail && !photos[0].HasThumbnail).ConfigureAwait(true);

                ThumbnailImage first = view.GetVisualDescendants().OfType<ThumbnailImage>().Single(t => ReferenceEquals(t.DataContext, photos[0]));
                Assert.Null(first.Source);
                Assert.True(read.Distinct().Count() < 150, $"{read.Distinct().Count()} tiles read");
            }
            finally
            {
                window.Close();
            }
        });

    // The view shows no sign of a neighbour being ready but what it holds, and it holds that privately.
    private static Dictionary<byte[], Bitmap?> DecodedOf(PhotoViewerView view)
        => Assert.IsType<Dictionary<byte[], Bitmap?>>(typeof(PhotoViewerView).GetField("_decoded", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(view));

    private static PhotoViewerViewModel Viewer()
        => new(
            new LocalizationService(),
            photo => Task.FromResult(photo.ImageBytes),
            photo => Task.FromResult(photo.ImageBytes),
            _ => Task.FromResult<(int Count, bool LikedByMe)?>(null),
            _ => { },
            _ => Task.CompletedTask,
            _ => Task.CompletedTask);

    private static PhotoFilmstripItemViewModel Photo(PhotoViewerViewModel viewer, byte[]? bytes)
        => new(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "anh.png",
            "An",
            "A",
            0,
            "2026-12-18",
            "18/12",
            "04:00",
            bytes,
            0,
            false,
            viewer.SelectPhotoById);

    private static ChatAttachmentPreview Attachment(byte[]? bytes)
        => ChatAttachmentPreview.Create(Guid.CreateVersion7(), "anh.png", "image/png", 1024, bytes);

    private static Window Show(Control content)
    {
        Window window = HeadlessWindows.Track(new Window { Width = 900, Height = 700, Content = content });
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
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

    private static byte[] Png(int width, int height)
    {
        using WriteableBitmap bitmap = new(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using MemoryStream ms = new();
        bitmap.Save(ms, new PngBitmapEncoderOptions());
        return ms.ToArray();
    }
}
