// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Nx.UI.Components.Controls;
using Nx.UI.Components.Media;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Timeline.Attachments;

/// <summary>
/// A control that decodes on the pool takes its dispatcher before it goes there. Asked for on the pool thread when the
/// decode ends, it is whichever one is current then: between two headless dispatches that read makes one the pool
/// thread owns, and a dispatch being set up at that moment fails. The test shows which dispatcher was taken: a late
/// decode must not reach a dispatch other than the one that asked for it.
/// The avatar control has no way to hold its decode back; the architecture rule on the pool and the dispatcher covers it.
/// </summary>
[Collection("Headless")]
public sealed class PictureDecodeThreadHeadlessTests
{
    // The decode puts its picture in the cache immediately before it posts; this is the time left for the post itself.
    private static readonly TimeSpan s_posted = TimeSpan.FromMilliseconds(300);

    [Fact]
    public async Task AThumbnailDecodedAfterItsDispatchEnded_IsNotPostedToTheNextOne()
    {
        using ManualResetEventSlim held = new();
        Guid objectId = Guid.CreateVersion7();
        ThumbnailImage image = await DispatchAsync(() =>
        {
            ThumbnailCache.Shared.Clear();
            WriteableBitmap picture = Bitmap(2, 2);
            return new ThumbnailImage
            {
                Codec = (_, _) =>
                {
                    _ = held.Wait(TimeSpan.FromSeconds(30));
                    return picture;
                },
                // Before the bytes: the decode they start is cached under this id.
                ObjectId = objectId,
                Bytes = Png(2, 2),
            };
        }).ConfigureAwait(true);

        bool shown = await DispatchAsync(() =>
        {
            held.Set();
            // 256 is the default decode width, and no window scales it.
            Assert.True(SpinWait.SpinUntil(() => ThumbnailCache.Shared.TryGet(new ThumbnailKey(objectId, 256), out _), TimeSpan.FromSeconds(30)));
            Thread.Sleep(s_posted);
            Dispatcher.UIThread.RunJobs();
            return image.Source is not null;
        }).ConfigureAwait(true);

        Assert.False(shown);
    }

    private static Task<T> DispatchAsync<T>(Func<T> body)
        => SharedHeadlessSession.Instance.Dispatch(body, CancellationToken.None);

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
