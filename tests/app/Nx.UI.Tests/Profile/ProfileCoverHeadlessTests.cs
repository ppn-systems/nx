// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Views.Profile;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Scenes;
using Xunit;

namespace Nx.UI.Tests.Profile;

/// <summary>The cover of a profile is decoded off the UI thread, and is never the one of the person shown before.</summary>
[Collection("Headless")]
public sealed class ProfileCoverHeadlessTests
{
    [Fact]
    public async Task TheCover_IsDecodedOffTheUIThreadForItsBox_AndTheFormerOneGoesAtOnce()
    {
        using ManualResetEventSlim held = new();
        _ = await SharedHeadlessSession.Instance.Dispatch(async () =>
        {
            ProfileDialogView view = new();
            ThumbnailImage cover = Assert.Single(view.GetLogicalDescendants().OfType<ThumbnailImage>());
            Dispatcher ui = Dispatcher.UIThread;
            WriteableBitmap[] pictures = [Bitmap(2, 2), Bitmap(2, 2)];
            int calls = 0;
            bool onUI = true;
            int? asked = 0;
            cover.Codec = (stream, width) =>
            {
                int call = Interlocked.Increment(ref calls) - 1;
                if (call == 0)
                {
                    onUI = ui.CheckAccess();
                    asked = width;
                }
                else
                {
                    _ = held.Wait(TimeSpan.FromSeconds(30));
                }

                return pictures[call];
            };

            // Six to one, wider than the box of 420 by 132: its height decides, 132 x 6 pixels across.
            cover.Bytes = Png(1800, 300);
            await PictureScene.UntilAsync(() =>
            {
                Dispatcher.UIThread.RunJobs();
                return cover.Source == pictures[0];
            }).ConfigureAwait(true);
            Assert.False(onUI);
            Assert.Equal(792, asked);

            cover.Bytes = Png(1800, 300);
            Assert.Null(cover.Source);
            held.Set();
            await PictureScene.UntilAsync(() =>
            {
                Dispatcher.UIThread.RunJobs();
                return cover.Source == pictures[1];
            }).ConfigureAwait(true);
            return true;
        }, CancellationToken.None).ConfigureAwait(true);
    }

    [Fact]
    public async Task ADecodeHeightSetAfterThePicture_DecodesItForTheNewBox()
    {
        _ = await SharedHeadlessSession.Instance.Dispatch(async () =>
        {
            // Every width asked, not the last one: a decode for the former box may already be on a pool thread, where
            // cancelling does not stop it, and ask after the one that counts.
            ConcurrentQueue<int> asked = new();
            ThumbnailImage picture = new()
            {
                Codec = (_, width) =>
                {
                    asked.Enqueue(width ?? 0);
                    return Bitmap(2, 2);
                },
                Stretch = Stretch.UniformToFill,
                DecodeWidth = 420,
                Bytes = Png(1800, 300),
                // Last, after everything else has already asked for a decode.
                DecodeHeight = 132,
            };

            await PictureScene.UntilAsync(() => asked.Contains(792)).ConfigureAwait(true);
            return true;
        }, CancellationToken.None).ConfigureAwait(true);
    }

    private static WriteableBitmap Bitmap(int width, int height)
        => new(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);

    private static byte[] Png(int width, int height)
    {
        using WriteableBitmap bitmap = Bitmap(width, height);
        using MemoryStream stream = new();
        bitmap.Save(stream, new PngBitmapEncoderOptions());
        return stream.ToArray();
    }
}
