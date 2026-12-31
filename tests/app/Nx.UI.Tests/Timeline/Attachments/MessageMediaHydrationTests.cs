// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Attachments;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.Attachments;

public sealed class MessageMediaHydrationTests
{
    private static readonly Guid s_roomId = Guid.Parse("01930000-0000-7000-8000-0000000000a1");

    private sealed class FakeStorage : IObjectStorageWorkspaceSession
    {
        private readonly HashSet<Guid> _cached = [];
        private readonly HashSet<Guid> _vanished = [];
        private TaskCompletionSource _downloadGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _downloadCalls;
        private int _cacheReadCalls;

        public int DownloadCalls => Volatile.Read(ref _downloadCalls);

        public int CacheReadCalls => Volatile.Read(ref _cacheReadCalls);

        public void AddCached(Guid id) => _ = _cached.Add(id);

        /// <summary>Cached by name only: the file is gone, so the read finds nothing.</summary>
        public void AddVanished(Guid id) => _ = _vanished.Add(id);

        public void Restore(Guid id) => _ = _vanished.Remove(id);

        public bool DiskReadThrows { get; set; }

        public bool DownloadFails { get; set; }

        public void ReleaseDownloads() => _downloadGate.TrySetResult();

        /// <summary>A download that starts from now on stays out until the next release.</summary>
        public void HoldDownloads() => _downloadGate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<byte[]?> DownloadObjectBytesAsync(Guid objectId, CancellationToken ct = default)
        {
            _ = Interlocked.Increment(ref _downloadCalls);
            await _downloadGate.Task.ConfigureAwait(false);
            return this.DownloadFails ? null : [7, 7, 7];
        }

        /// <summary>Run once, inside the next question whether a file is on the device.</summary>
        public Action? OnNextCachedCheck { get; set; }

        public bool IsObjectCachedLocally(Guid objectId)
        {
            Action? during = this.OnNextCachedCheck;
            this.OnNextCachedCheck = null;
            during?.Invoke();
            return _cached.Contains(objectId) || _vanished.Contains(objectId);
        }

        public Task<byte[]?> TryReadCachedObjectBytesAsync(Guid objectId, CancellationToken ct = default)
        {
            _ = Interlocked.Increment(ref _cacheReadCalls);
            if (this.DiskReadThrows)
            {
                throw new System.IO.IOException("disk read");
            }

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
        => await tcs.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

    [Fact]
    public async Task CachedImage_IsReadFromDisk_WithZeroDownloadCalls()
    {
        FakeStorage storage = new();
        Guid objectId = Guid.CreateVersion7();
        storage.AddCached(objectId);
        ChatMessageItem msg = Message(objectId);
        TaskCompletionSource<(Guid, byte[], bool)> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        MessageMediaHydrator hydrator = new(storage, new FakeSynchronousUIDispatcher());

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
        MessageMediaHydrator hydrator = new(storage, new FakeSynchronousUIDispatcher());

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
        MessageMediaHydrator hydrator = new(storage, new FakeSynchronousUIDispatcher());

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
        MessageMediaHydrator hydrator = new(storage, new FakeSynchronousUIDispatcher());

        hydrator.Hydrate(
            s_roomId,
            [Message(objectId, recalled: true), Message(objectId, isImage: false), Message(Guid.Empty)],
            allowNetworkDownload: true,
            (_, _, _, _) => { });

        Assert.Equal(0, storage.DownloadCalls);
        Assert.Equal(0, storage.CacheReadCalls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiskOnlyLoadThatFindsNothing_IsRetried_AndShowsTheImageLater(bool readThrows)
    {
        FakeStorage storage = new() { DiskReadThrows = readThrows };
        Guid objectId = Guid.CreateVersion7();
        storage.AddVanished(objectId);
        ChatMessageItem msg = Message(objectId);
        TaskCompletionSource<(Guid, byte[], bool)> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        MessageMediaHydrator hydrator = new(storage, new FakeSynchronousUIDispatcher());
        void Hydrate() => hydrator.Hydrate(s_roomId, [msg], allowNetworkDownload: false, (_, id, bytes, disk) => tcs.TrySetResult((id, bytes, disk)));

        Hydrate();
        await PictureScene.UntilAsync(() => storage.CacheReadCalls == 1).ConfigureAwait(true);

        // A click downloaded the file again. The first load may still be finishing, so ask until it has.
        storage.DiskReadThrows = false;
        storage.Restore(objectId);
        storage.AddCached(objectId);
        await PictureScene.UntilAsync(() =>
            {
                Hydrate();
                return tcs.Task.IsCompleted;
            }).ConfigureAwait(true);

        (_, byte[] shown, _) = await WaitReadyAsync(tcs).ConfigureAwait(true);
        Assert.Equal(new byte[] { 1, 2, 3 }, shown);
        Assert.Equal(0, storage.DownloadCalls);
    }

    [Fact]
    public async Task FailedDownload_IsNotRepeated()
    {
        FakeStorage storage = new() { DownloadFails = true };
        storage.ReleaseDownloads();
        Guid objectId = Guid.CreateVersion7();
        ChatMessageItem msg = Message(objectId);
        // Another message with the same object: it has no load of its own that could still be running.
        ChatMessageItem again = Message(objectId);
        MessageMediaHydrator hydrator = new(storage, new FakeSynchronousUIDispatcher());
        void Hydrate(ChatMessageItem item) => hydrator.Hydrate(s_roomId, [item], allowNetworkDownload: true, (_, _, _, _) => { });

        Hydrate(msg);
        await PictureScene.UntilAsync(() => storage.DownloadCalls == 1).ConfigureAwait(true);

        // The failure is remembered once the message is taken for a read of the device alone. Each further call can take
        // it again, so the reads are counted no further than "one has happened".
        storage.AddVanished(objectId);
        await PictureScene.UntilAsync(() =>
            {
                Hydrate(msg);
                return storage.CacheReadCalls >= 1;
            }).ConfigureAwait(true);

        // Not on the device: nothing is started for the other message. A download started here would stay out and hold
        // it, so the read of the device asked for next would never reach it.
        storage.Restore(objectId);
        storage.HoldDownloads();
        Hydrate(again);
        storage.AddCached(objectId);
        TaskCompletionSource<(Guid, byte[], bool)> read = new(TaskCreationOptions.RunContinuationsAsynchronously);
        hydrator.Hydrate(s_roomId, [again], allowNetworkDownload: true, (_, id, bytes, disk) => read.TrySetResult((id, bytes, disk)));
        (_, _, bool fromDisk) = await WaitReadyAsync(read).ConfigureAwait(true);
        Assert.True(fromDisk);
        Assert.Equal(1, storage.DownloadCalls);
    }

    [Fact]
    public async Task ALoadThatFailsWhileItsMessageIsAskedForAgain_IsNotRepeated()
    {
        FakeStorage storage = new() { DownloadFails = true };
        ChatMessageItem msg = Message(Guid.CreateVersion7());
        MessageMediaHydrator hydrator = new(storage, new FakeSynchronousUIDispatcher());
        void Hydrate() => hydrator.Hydrate(s_roomId, [msg], allowNetworkDownload: true, (_, _, _, _) => { });
        // The messages being loaded. Nothing outside the class says that a failed load has let go of its message.
        ConcurrentDictionary<Guid, byte> loading = (ConcurrentDictionary<Guid, byte>)typeof(MessageMediaHydrator)
            .GetField("_pending", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(hydrator)!;

        Hydrate();
        await PictureScene.UntilAsync(() => storage.DownloadCalls == 1).ConfigureAwait(true);

        // The first load ends between what the second call asks the storage and what it decides.
        storage.OnNextCachedCheck = () =>
        {
            storage.ReleaseDownloads();
            Assert.True(SpinWait.SpinUntil(() => loading.IsEmpty, TimeSpan.FromSeconds(30)));
            // A download started from here on stays out, and so does its message.
            storage.HoldDownloads();
        };
        // On a thread of its own: the hook blocks, and the failing load it waits for must not be queued behind it.
        await Task.Factory.StartNew(Hydrate, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).ConfigureAwait(true);

        Assert.True(loading.IsEmpty);
        Assert.Equal(1, storage.DownloadCalls);
    }

    [Fact]
    public async Task FailedDownload_IsReadFromDisk_OnceTheFileIsThere()
    {
        FakeStorage storage = new() { DownloadFails = true };
        storage.ReleaseDownloads();
        Guid objectId = Guid.CreateVersion7();
        ChatMessageItem msg = Message(objectId);
        TaskCompletionSource<(Guid, byte[], bool)> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        MessageMediaHydrator hydrator = new(storage, new FakeSynchronousUIDispatcher());
        void Hydrate() => hydrator.Hydrate(s_roomId, [msg], allowNetworkDownload: true, (_, id, bytes, disk) => tcs.TrySetResult((id, bytes, disk)));

        Hydrate();
        await PictureScene.UntilAsync(() => storage.DownloadCalls == 1).ConfigureAwait(true);
        storage.AddCached(objectId);

        await PictureScene.UntilAsync(() =>
            {
                Hydrate();
                return tcs.Task.IsCompleted;
            }).ConfigureAwait(true);
        (_, byte[] shown, _) = await WaitReadyAsync(tcs).ConfigureAwait(true);
        Assert.Equal(new byte[] { 1, 2, 3 }, shown);
        Assert.Equal(1, storage.DownloadCalls);
    }

    [Fact]
    public async Task FailedDownload_IsNotRepeated_WhenTheFileOnTheDeviceCannotBeRead()
    {
        FakeStorage storage = new() { DownloadFails = true };
        storage.ReleaseDownloads();
        Guid objectId = Guid.CreateVersion7();
        ChatMessageItem msg = Message(objectId);
        MessageMediaHydrator hydrator = new(storage, new FakeSynchronousUIDispatcher());
        void Hydrate() => hydrator.Hydrate(s_roomId, [msg], allowNetworkDownload: true, (_, _, _, _) => { });

        Hydrate();
        await PictureScene.UntilAsync(() => storage.DownloadCalls == 1).ConfigureAwait(true);
        storage.AddVanished(objectId);

        await PictureScene.UntilAsync(() =>
            {
                Hydrate();
                return storage.CacheReadCalls >= 3;
            }).ConfigureAwait(true);
        Assert.Equal(1, storage.DownloadCalls);
    }

    [Fact]
    public async Task FailureOfALoadStartedBeforeAReconnect_IsNotRemembered()
    {
        FakeStorage storage = new() { DownloadFails = true };
        ChatMessageItem msg = Message(Guid.CreateVersion7());
        MessageMediaHydrator hydrator = new(storage, new FakeSynchronousUIDispatcher());
        void Hydrate() => hydrator.Hydrate(s_roomId, [msg], allowNetworkDownload: true, (_, _, _, _) => { });

        Hydrate();
        await PictureScene.UntilAsync(() => storage.DownloadCalls == 1).ConfigureAwait(true);
        hydrator.ForgetFailures();
        storage.ReleaseDownloads();

        await PictureScene.UntilAsync(() =>
            {
                Hydrate();
                return storage.DownloadCalls >= 2;
            }).ConfigureAwait(true);
    }

    [Fact]
    public async Task AttachmentStatus_IsOnDevice_WhenCached()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 4, 0, 0, TimeSpan.Zero));
        LocalizationService loc = new();
        FakeFilePickerService picker = new();
        FakeWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel ws = new(session, new FakeSynchronousUIDispatcher(), loc, picker, time);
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
                await ws.MessageComposer.Attachments.PickAndSendImageCommand.ExecuteAsync(null).ConfigureAwait(true);
                await ws.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

                MessageEntryViewModel img = ws.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Last();
                Assert.True(img.Card!.IsAttachmentCachedOnDevice);
                Assert.Equal(loc.Get("AttachmentOnDeviceStatus"), img.AttachmentStorageStatusText);
            }
        }
    }
}
