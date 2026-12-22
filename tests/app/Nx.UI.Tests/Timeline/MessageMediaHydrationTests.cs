// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

public sealed class MessageMediaHydrationTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-0000000000a1");

    private sealed class FakeStorage : IObjectStorageWorkspaceSession
    {
        private readonly HashSet<Guid> _cached = [];
        private readonly TaskCompletionSource _downloadGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _downloadCalls;
        private int _cacheReadCalls;

        public int DownloadCalls => Volatile.Read(ref _downloadCalls);

        public int CacheReadCalls => Volatile.Read(ref _cacheReadCalls);

        public void AddCached(Guid id) => _ = _cached.Add(id);

        public void ReleaseDownloads() => _downloadGate.TrySetResult();

        public async Task<byte[]?> DownloadObjectBytesAsync(Guid objectId, CancellationToken ct = default)
        {
            _ = Interlocked.Increment(ref _downloadCalls);
            await _downloadGate.Task.ConfigureAwait(false);
            return [7, 7, 7];
        }

        public bool IsObjectCachedLocally(Guid objectId) => _cached.Contains(objectId);

        public Task<byte[]?> TryReadCachedObjectBytesAsync(Guid objectId, CancellationToken ct = default)
        {
            _ = Interlocked.Increment(ref _cacheReadCalls);
            return Task.FromResult<byte[]?>(_cached.Contains(objectId) ? [1, 2, 3] : null);
        }
    }

    private static ChatMessageItem Message(Guid objectId, bool isImage = true, bool recalled = false)
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = s_roomId,
            RoomSeq = 1,
            SenderId = Guid.CreateVersion7(),
            SenderName = "An",
            IsRecalled = recalled,
            CreatedAtUtc = new DateTimeOffset(2026, 12, 18, 4, 0, 0, TimeSpan.Zero),
            Attachment = new ChatAttachmentPreview
            {
                ObjectId = objectId,
                FileName = "a.png",
                FileSizeLabel = "1 KB",
                PreviewTitle = "a.png",
                PreviewSummary = "image",
                IsImage = isImage,
            },
        };

    private static async Task<(Guid MessageId, byte[] Bytes, bool FromDisk)> WaitReadyAsync(TaskCompletionSource<(Guid, byte[], bool)> tcs)
        => await tcs.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

    [Fact]
    public async Task CachedImage_IsReadFromDisk_WithZeroDownloadCalls()
    {
        FakeStorage storage = new();
        Guid objectId = Guid.CreateVersion7();
        storage.AddCached(objectId);
        ChatMessageItem msg = Message(objectId);
        TaskCompletionSource<(Guid, byte[], bool)> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        MessageMediaHydrator hydrator = new(storage, new SynchronousUIDispatcher());

        hydrator.Hydrate(s_roomId, [msg], allowNetworkDownload: false, (_, id, bytes, disk) => tcs.TrySetResult((id, bytes, disk)));

        (Guid id, byte[] bytes, bool fromDisk) = await WaitReadyAsync(tcs).ConfigureAwait(true);
        Assert.Equal(msg.MessageId, id);
        Assert.Equal(new byte[] { 1, 2, 3 }, bytes);
        Assert.True(fromDisk);
        Assert.Equal(0, storage.DownloadCalls);
    }

    [Fact]
    public async Task MissingImage_IsDownloadedOnce_WhenAutoPreloadOn()
    {
        FakeStorage storage = new();
        ChatMessageItem msg = Message(Guid.CreateVersion7());
        TaskCompletionSource<(Guid, byte[], bool)> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        MessageMediaHydrator hydrator = new(storage, new SynchronousUIDispatcher());

        hydrator.Hydrate(s_roomId, [msg], allowNetworkDownload: true, (_, id, bytes, disk) => tcs.TrySetResult((id, bytes, disk)));
        hydrator.Hydrate(s_roomId, [msg], allowNetworkDownload: true, (_, id, bytes, disk) => tcs.TrySetResult((id, bytes, disk)));
        storage.ReleaseDownloads();

        (_, byte[] bytes, bool fromDisk) = await WaitReadyAsync(tcs).ConfigureAwait(true);
        Assert.Equal(new byte[] { 7, 7, 7 }, bytes);
        Assert.False(fromDisk);
        Assert.Equal(1, storage.DownloadCalls);
    }

    [Fact]
    public void MissingImage_NotDownloaded_WhenAutoPreloadOff()
    {
        FakeStorage storage = new();
        MessageMediaHydrator hydrator = new(storage, new SynchronousUIDispatcher());

        hydrator.Hydrate(s_roomId, [Message(Guid.CreateVersion7())], allowNetworkDownload: false, (_, _, _, _) => { });

        Assert.Equal(0, storage.DownloadCalls);
        Assert.Equal(0, storage.CacheReadCalls);
    }

    [Fact]
    public void RecalledOrNonImage_IsSkipped()
    {
        FakeStorage storage = new();
        Guid objectId = Guid.CreateVersion7();
        storage.AddCached(objectId);
        MessageMediaHydrator hydrator = new(storage, new SynchronousUIDispatcher());

        hydrator.Hydrate(
            s_roomId,
            [Message(objectId, recalled: true), Message(objectId, isImage: false), Message(Guid.Empty)],
            allowNetworkDownload: true,
            (_, _, _, _) => { });

        Assert.Equal(0, storage.DownloadCalls);
        Assert.Equal(0, storage.CacheReadCalls);
    }

    [Fact]
    public async Task AttachmentStatus_IsOnDevice_WhenCached()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 4, 0, 0, TimeSpan.Zero));
        LocalizationService loc = new();
        InMemoryFilePickerService picker = new();
        ShowcaseWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel ws = new(session, new SynchronousUIDispatcher(), loc, picker, time);
            await using (ws.ConfigureAwait(true))
            {
                await ws.InitializeAsync().ConfigureAwait(true);
                picker.NextImages.Add(new PickedMediaFile
                {
                    FileName = "a.jpg",
                    ContentType = "image/jpeg",
                    Data = [0x89, 0x50, 0x4E, 0x47],
                    ImageWidth = 10,
                    ImageHeight = 10,
                });
                await ws.MessageComposer.PickAndSendImageCommand.ExecuteAsync(null).ConfigureAwait(true);
                await ws.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

                MessageEntryViewModel img = ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Last();
                Assert.True(img.Card!.IsAttachmentCachedOnDevice);
                Assert.Equal(loc.Get("AttachmentOnDeviceStatus"), img.AttachmentStorageStatusText);
            }
        }
    }
}
