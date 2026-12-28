// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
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
using Nx.UI.Components.Controls;
using Nx.UI.Components.Converters;
using Nx.UI.Components.Services;
using Nx.UI.Components.Views;
using Nx.UI.Core.Localization;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.SharedMedia;
using Xunit;

namespace Nx.UI.Tests.SharedMedia;

/// <summary>The bitmaps of pictures: copying leaves the shared one alone, and the filmstrip decodes at tile size.</summary>
[Collection("Headless")]
public sealed class PictureBitmapHeadlessTests
{
    [Fact]
    public Task CopyingAPictureTwice_LeavesTheSharedBitmapDrawable()
        => OnUiAsync(async () =>
        {
            byte[] bytes = Png(40, 30);
            Bitmap shown = Assert.IsType<Bitmap>(
                ByteArrayToBitmapConverter.Instance.Convert(bytes, typeof(Bitmap), null, CultureInfo.InvariantCulture), exactMatch: false);
            Window window = Show(new Border());
            try
            {
                ClipboardService clipboard = new(window);
                await clipboard.SetImageAsync(bytes).ConfigureAwait(true);
                await clipboard.SetImageAsync(bytes).ConfigureAwait(true);

                using RenderTargetBitmap target = new(new PixelSize(40, 30));
                using (Avalonia.Media.DrawingContext context = target.CreateDrawingContext())
                {
                    context.DrawImage(shown, new Rect(0, 0, 40, 30));
                }

                using MemoryStream saved = new();
                shown.Save(saved, new PngBitmapEncoderOptions());
                Assert.NotEqual(0, saved.Length);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task Filmstrip_DecodesALargePictureAtTileSize_AndKeepsThePlaceholderOfAnUndecodableOne()
        => OnUiAsync(async () =>
        {
            PhotoViewerViewModel viewer = new(
                new LocalizationService(),
                photo => Task.FromResult(photo.ImageBytes),
                photo => Task.FromResult(photo.ImageBytes),
                _ => Task.FromResult<(int Count, bool LikedByMe)?>(null),
                _ => { },
                _ => Task.CompletedTask,
                _ => Task.CompletedTask);
            PhotoViewerView view = new() { DataContext = viewer };
            Window window = Show(view);
            try
            {
                PhotoFilmstripItemViewModel large = Photo(viewer, Png(1200, 1200));
                PhotoFilmstripItemViewModel broken = Photo(viewer, [1, 2, 3, 4, 5, 6, 7, 8]);
                viewer.Open("phòng", [large, broken], large.MessageId);

                ThumbnailImage Tile(PhotoFilmstripItemViewModel photo)
                    => view.GetVisualDescendants().OfType<ThumbnailImage>().Single(t => ReferenceEquals(t.DataContext, photo));
                await WaitAsync(() => view.GetVisualDescendants().OfType<ThumbnailImage>().Count() == 2
                    && Tile(large).Source is not null && !broken.HasThumbnail).ConfigureAwait(true);

                Assert.Equal(76, Assert.IsType<Bitmap>(Tile(large).Source, exactMatch: false).PixelSize.Width);
                Assert.True(Tile(large).IsVisible);
                Assert.False(Tile(broken).IsVisible);
                Grid tile = Assert.IsType<Grid>(Tile(broken).Parent);
                Assert.True(tile.Children.OfType<PathIcon>().Single().IsVisible);
            }
            finally
            {
                window.Close();
            }
        });

    [Fact]
    public Task FilmstripTile_DrawsBytesThatArriveAfterItIsShown()
        => OnUiAsync(async () =>
        {
            TaskCompletionSource<byte[]?> load = new();
            PhotoViewerViewModel viewer = new(
                new LocalizationService(),
                _ => load.Task,
                _ => load.Task,
                _ => Task.FromResult<(int Count, bool LikedByMe)?>(null),
                _ => { },
                _ => Task.CompletedTask,
                _ => Task.CompletedTask);
            PhotoViewerView view = new() { DataContext = viewer };
            Window window = Show(view);
            try
            {
                PhotoFilmstripItemViewModel photo = Photo(viewer, null);
                viewer.Open("phòng", [photo], photo.MessageId);
                ThumbnailImage? Tile()
                    => view.GetVisualDescendants().OfType<ThumbnailImage>().SingleOrDefault(t => ReferenceEquals(t.DataContext, photo));
                await WaitAsync(() => Tile() is not null).ConfigureAwait(true);
                Assert.False(Tile()!.IsVisible);

                photo.ImageBytes = Png(200, 200);
                await WaitAsync(() => Tile() is { IsVisible: true, Source: not null }).ConfigureAwait(true);
            }
            finally
            {
                window.Close();
            }
        });

    private static PhotoFilmstripItemViewModel Photo(PhotoViewerViewModel viewer, byte[]? bytes)
        => new(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "anh.png",
            "An",
            "A",
            0,
            new DateTimeOffset(2026, 12, 18, 4, 0, 0, TimeSpan.Zero),
            "2026-12-18",
            "18/12",
            "04:00",
            bytes,
            0,
            false,
            viewer.SelectPhotoById);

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
