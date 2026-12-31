// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Media;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.Timeline.Attachments;
using Xunit;

namespace Nx.UI.Tests.Timeline.Attachments;

[Collection("Headless")]
public sealed class ThumbnailDecodingTests
{
    [Fact]
    public async Task DecodeToWidth_Returns_BitmapNoWiderThanRequested()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            static () =>
            {
                byte[] png = Png(1200, 800);
                using Bitmap? bitmap = ThumbnailDecoder.TryDecodeToWidth(png, 128);
                Assert.NotNull(bitmap);
                Assert.True(bitmap.PixelSize.Width <= 128);
                Assert.True(Math.Abs((bitmap.PixelSize.Height * 1200) - (bitmap.PixelSize.Width * 800)) <= 1200);
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task DecodeToWidth_SmallSource_IsNotUpscaled()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            static () =>
            {
                using Bitmap? bitmap = ThumbnailDecoder.TryDecodeToWidth(Png(10, 10), 200);
                Assert.NotNull(bitmap);
                Assert.True(bitmap.PixelSize.Width <= 10);
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task Decode_OversizedPayload_IsRejected()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            static () =>
            {
                byte[] big = new byte[ThumbnailDecoder.MaxSourceBytes + 1];
                Assert.Null(ThumbnailDecoder.TryDecodeToWidth(big, 128));
                Assert.Null(ThumbnailDecoder.TryDecodeFull(big));
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task DecodeFull_WideImage_IsCappedAtMaxDecodeDimension()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            static () =>
            {
                using Bitmap? wide = ThumbnailDecoder.TryDecodeFull(Png(5000, 10));
                Assert.NotNull(wide);
                Assert.Equal(ThumbnailDecoder.MaxDecodeDimension, wide.PixelSize.Width);

                using Bitmap? normal = ThumbnailDecoder.TryDecodeFull(Png(800, 600));
                Assert.NotNull(normal);
                Assert.Equal(new PixelSize(800, 600), normal.PixelSize);
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task DecodeToWidth_CorruptBytes_ReturnsNull()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            static () =>
            {
                byte[] junk = [1, 2, 3, 4, 5, 6, 7, 8];
                Assert.Null(ThumbnailDecoder.TryDecodeToWidth(junk, 64));
                Assert.Null(ThumbnailDecoder.TryDecodeFull(junk));
                Assert.Null(ThumbnailDecoder.TryDecodeToWidth(null, 64));
                Assert.Null(ThumbnailDecoder.TryDecodeToWidth(Png(10, 10), 0));
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task Decode_HostileDeclaredDimensions_AreRejectedBeforeDecoding()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            static () =>
            {
                // A real 8x8 PNG whose IHDR is patched to declare 30000x30000 (a few hundred bytes of payload).
                byte[] hostile = Png(8, 8);
                WriteBigEndian(hostile, 16, 30000);
                WriteBigEndian(hostile, 20, 30000);
                Assert.True(hostile.Length < 4096);
                Assert.Null(ThumbnailDecoder.TryDecodeToWidth(hostile, 128));
                Assert.Null(ThumbnailDecoder.TryDecodeFull(hostile));

                // Narrow but huge in total pixels: 100 x 1,000,000.
                byte[] tall = Png(8, 8);
                WriteBigEndian(tall, 16, 100);
                WriteBigEndian(tall, 20, 1_000_000);
                Assert.Null(ThumbnailDecoder.TryDecodeToWidth(tall, 128));
                Assert.Null(ThumbnailDecoder.TryDecodeFull(tall));

                // Unrecognised header: refused, never handed to a decoder.
                Assert.Null(ThumbnailDecoder.TryDecodeFull(new byte[256]));
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task AvatarBadge_ClearsPreviousBitmap_WhenSourceChanges()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            () =>
            {
                Nx.UI.Components.Controls.AvatarBadgeControl avatar = new() { Initials = "AB", AvatarSize = 40 };
                Avalonia.Controls.Window window = new() { Content = avatar };
                window.Show();
                try
                {
                    avatar.ImageBytes = Png(64, 64);
                    Assert.False(avatar.HasAvatarImage);
                    avatar.ImageBytes = Png(32, 32);
                    Assert.False(avatar.HasAvatarImage);
                    Assert.Null(avatar.AvatarBitmap);
                }
                finally
                {
                    window.Close();
                }
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(2000, 200, 2000, 200)]
    [InlineData(1200, 300, 1024, 256)]
    [InlineData(200, 2000, 200, 2000)]
    [InlineData(1000, 4000, 256, 1024)]
    [InlineData(1000, 1000, 256, 256)]
    public async Task FillingThumbnail_CoversTheTileWithoutScalingUp(int width, int height, int decodedWidth, int decodedHeight)
    {
        PixelSize decoded = await DecodedSizeAsync(width, height, Stretch.UniformToFill).ConfigureAwait(true);

        Assert.Equal(new PixelSize(decodedWidth, decodedHeight), decoded);
    }

    [Theory]
    [InlineData(8000, 500)]
    [InlineData(500, 30000)]
    public async Task FillingThumbnail_ExtremeShape_StaysWithinThePixelLimit(int width, int height)
    {
        PixelSize decoded = await DecodedSizeAsync(width, height, Stretch.UniformToFill).ConfigureAwait(true);

        long pixels = (long)decoded.Width * decoded.Height;
        Assert.InRange(pixels, ThumbnailDecoder.MaxFillPixels * 9 / 10, ThumbnailDecoder.MaxFillPixels);
    }

    [Fact]
    public async Task ShapeThatNoWidthCanBound_IsUnreadable()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            static () =>
            {
                byte[] strip = Png(8, 8);
                WriteBigEndian(strip, 16, 1);
                WriteBigEndian(strip, 20, 2_000_000);

                Assert.Equal(0, ThumbnailDecoder.FillWidth(1, 2_000_000, 256));
                Assert.Null(ThumbnailDecoder.TryDecodeToWidth(strip, 0, out bool unreadable));
                Assert.True(unreadable);

                // Wide: the scaled height would be zero.
                Assert.Null(ThumbnailDecoder.TryDecodeToWidth(Png(3000, 1), 256, out unreadable));
                Assert.True(unreadable);
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task Cache_KeepsTheFittingAndTheFillingSizeOfOneObjectApart()
    {
        Guid objectId = Guid.NewGuid();

        PixelSize fitting = await DecodedSizeAsync(1200, 300, Stretch.Uniform, objectId).ConfigureAwait(true);
        PixelSize filling = await DecodedSizeAsync(1200, 300, Stretch.UniformToFill, objectId).ConfigureAwait(true);
        PixelSize fittingAgain = await DecodedSizeAsync(1200, 300, Stretch.Uniform, objectId).ConfigureAwait(true);

        Assert.Equal(new PixelSize(256, 64), fitting);
        Assert.Equal(new PixelSize(1024, 256), filling);
        Assert.Equal(fitting, fittingAgain);
    }

    [Theory]
    [InlineData(typeof(OutOfMemoryException))]
    [InlineData(typeof(InvalidOperationException))]
    public async Task ResourceFailure_IsNotRecorded_AndALaterAttachDecodes(Type failure)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                byte[] png = Png(8, 8);
                List<byte[]> reported = [];
                ThumbnailImage image = new() { DecodeFailedCommand = new RelayCommand<byte[]>(b => reported.Add(b!)) };
                Border tile = new() { Child = image };
                Window window = new() { Content = tile };
                window.Show();
                try
                {
                    // An earlier picture, which the failed decode's dispatcher step clears: the control stays
                    // attached until that step, the one that would record, has run.
                    image.Bytes = Png(9, 9);
                    await WaitAsync(() => image.Source is not null).ConfigureAwait(true);
                    image.Codec = (_, _) => throw (Exception)Activator.CreateInstance(failure)!;
                    image.Bytes = png;
                    await WaitAsync(() => image.Source is null).ConfigureAwait(true);

                    Assert.False(UndecodableImages.Contains(png));
                    Assert.Empty(reported);

                    tile.Child = null;
                    image.Codec = null;
                    tile.Child = image;
                    await WaitAsync(() => image.Source is not null).ConfigureAwait(true);
                }
                finally
                {
                    window.Close();
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task StretchSetAfterTheBytes_DecodesAgainForTheNewStretch()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            static async () =>
            {
                ThumbnailImage image = new() { Stretch = Stretch.Uniform };
                Window window = new() { Content = new Border { Width = 84, Height = 84, Child = image } };
                window.Show();
                try
                {
                    image.Bytes = Png(1200, 300);
                    await WaitAsync(() => image.Source is Bitmap { PixelSize.Width: 256 }).ConfigureAwait(true);

                    image.Stretch = Stretch.UniformToFill;
                    await WaitAsync(() => image.Source is Bitmap { PixelSize.Width: 1024 }).ConfigureAwait(true);
                }
                finally
                {
                    window.Close();
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failure_IsRecordedOnlyInTheDispatcherStepThatReportsIt(bool superseded)
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                using ManualResetEventSlim attempted = new();
                byte[] broken = Png(8, 8);
                List<byte[]> reported = [];
                ThumbnailImage image = new()
                {
                    DecodeFailedCommand = new RelayCommand<byte[]>(b => reported.Add(b!)),
                    Codec = (_, _) =>
                    {
                        attempted.Set();
                        throw new ArgumentException("broken");
                    },
                };
                Window window = new() { Content = image };
                window.Show();
                try
                {
                    image.Bytes = broken;

                    // This thread is the dispatcher, so nothing posted can run until it yields. The bounded spin
                    // gives the pool thread time to finish: there is no signal for "did not write".
                    Assert.True(attempted.Wait(TimeSpan.FromSeconds(30)));
                    Assert.False(SpinWait.SpinUntil(() => UndecodableImages.Contains(broken), TimeSpan.FromMilliseconds(500)));

                    if (superseded)
                    {
                        image.Codec = null;
                        image.Bytes = Png(9, 9);
                        await WaitAsync(() => image.Source is not null).ConfigureAwait(true);
                        Assert.False(UndecodableImages.Contains(broken));
                        Assert.Empty(reported);
                    }
                    else
                    {
                        await WaitAsync(() => reported.Count > 0).ConfigureAwait(true);
                        Assert.True(UndecodableImages.Contains(broken));
                        Assert.Same(broken, Assert.Single(reported));
                    }
                }
                finally
                {
                    window.Close();
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private static Task<PixelSize> DecodedSizeAsync(int width, int height, Stretch stretch, Guid objectId = default)
        => SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                ThumbnailImage image = new() { Stretch = stretch, ObjectId = objectId };
                Window window = new() { Content = new Border { Width = 84, Height = 84, Child = image } };
                window.Show();
                try
                {
                    image.Bytes = Png(width, height);
                    await WaitAsync(() => image.Source is not null).ConfigureAwait(true);
                    return ((Bitmap)image.Source!).PixelSize;
                }
                finally
                {
                    window.Close();
                }
            },
            CancellationToken.None);

    private static async Task WaitAsync(Func<bool> condition)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        while (!condition())
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10, timeout.Token).ConfigureAwait(true);
        }
    }

    private static void WriteBigEndian(byte[] b, int offset, int value)
    {
        b[offset] = (byte)(value >> 24);
        b[offset + 1] = (byte)(value >> 16);
        b[offset + 2] = (byte)(value >> 8);
        b[offset + 3] = (byte)value;
    }

    [Fact]
    public async Task ThumbnailCache_EvictsLeastRecentlyUsed_WhenOverBudget()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            static () =>
            {
                ThumbnailCache cache = new(64L * 64 * 4 * 2);
                ThumbnailKey a = new(Guid.NewGuid(), 64);
                ThumbnailKey b = new(Guid.NewGuid(), 64);
                ThumbnailKey c = new(Guid.NewGuid(), 64);
                cache.Add(a, Blank(64), cache.Generation);
                cache.Add(b, Blank(64), cache.Generation);
                Assert.True(cache.TryGet(a, out _));
                cache.Add(c, Blank(64), cache.Generation);

                Assert.Equal(2, cache.Count);
                Assert.False(cache.TryGet(b, out _));
                Assert.True(cache.TryGet(a, out _));
                Assert.True(cache.TryGet(c, out _));
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task ThumbnailCache_EntryLargerThanBudget_IsNotCached()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            static () =>
            {
                ThumbnailCache cache = new(64L * 64 * 4);
                cache.Add(new ThumbnailKey(Guid.NewGuid(), 128), Blank(128), cache.Generation);
                Assert.Equal(0, cache.Count);
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task ThumbnailCache_KeysByObjectIdAndWidth()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(
            static () =>
            {
                ThumbnailCache cache = new();
                Guid id = Guid.NewGuid();
                cache.Add(new ThumbnailKey(id, 64), Blank(64), cache.Generation);
                cache.Add(new ThumbnailKey(id, 128), Blank(128), cache.Generation);
                Assert.Equal(2, cache.Count);
                Assert.True(cache.TryGet(new ThumbnailKey(id, 64), out Bitmap? small));
                Assert.True(cache.TryGet(new ThumbnailKey(id, 128), out Bitmap? large));
                Assert.Equal(64, small!.PixelSize.Width);
                Assert.Equal(128, large!.PixelSize.Width);
                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private static WriteableBitmap Blank(int size)
        => new(new PixelSize(size, size), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);

    private static byte[] Png(int width, int height)
    {
        using WriteableBitmap bitmap = new(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using MemoryStream ms = new();
        bitmap.Save(ms, new PngBitmapEncoderOptions());
        return ms.ToArray();
    }
}
