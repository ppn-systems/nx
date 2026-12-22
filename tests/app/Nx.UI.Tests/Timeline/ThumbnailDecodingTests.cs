// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Nx.UI.Components.Media;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Timeline;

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
                cache.Add(a, Blank(64));
                cache.Add(b, Blank(64));
                Assert.True(cache.TryGet(a, out _));
                cache.Add(c, Blank(64));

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
                cache.Add(new ThumbnailKey(Guid.NewGuid(), 128), Blank(128));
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
                cache.Add(new ThumbnailKey(id, 64), Blank(64));
                cache.Add(new ThumbnailKey(id, 128), Blank(128));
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
