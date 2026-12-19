// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class AvatarHydrationTests
{
    private static readonly Guid s_roomA = Guid.Parse("01930000-0000-7000-8000-00000000c001");
    private static readonly Guid s_roomB = Guid.Parse("01930000-0000-7000-8000-00000000c002");
    private static readonly Guid s_sender = Guid.Parse("01930000-0000-7000-8000-00000000d001");
    private static readonly Guid s_avatar = Guid.Parse("01930000-0000-7000-8000-00000000e001");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
    private readonly LocalizationService _loc = new();

    private sealed class FakeStorage : IObjectStorageWorkspaceSession
    {
        private readonly HashSet<Guid> _cached = [];
        private int _downloadCalls;
        private int _failuresRemaining;
        private readonly TaskCompletionSource _firstDownloadReturned = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task FirstDownloadReturned => this._firstDownloadReturned.Task;

        public int DownloadCalls => Volatile.Read(ref _downloadCalls);

        public void AddCached(Guid id) => _ = _cached.Add(id);

        public void FailNextDownloads(int count) => _failuresRemaining = count;

        public async Task<byte[]?> DownloadObjectBytesAsync(Guid objectId, CancellationToken ct = default)
        {
            _ = Interlocked.Increment(ref _downloadCalls);
            await Task.Delay(20, ct).ConfigureAwait(false);
            if (_failuresRemaining > 0)
            {
                _failuresRemaining--;
                _ = this._firstDownloadReturned.TrySetResult();
                return null;
            }

            return [9, 9, 9];
        }

        public bool IsObjectCachedLocally(Guid objectId) => _cached.Contains(objectId);

        public Task<byte[]?> TryReadCachedObjectBytesAsync(Guid objectId, CancellationToken ct = default)
            => Task.FromResult<byte[]?>(_cached.Contains(objectId) ? [1, 2, 3] : null);
    }

    private static async Task<T> WaitAsync<T>(Func<T?> probe)
        where T : class
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            T? v = probe();
            if (v is not null)
            {
                return v;
            }

            await Task.Delay(10).ConfigureAwait(true);
        }

        throw new TimeoutException("Condition not met in time.");
    }

    [Fact]
    public async Task CachedAvatar_ReadFromDisk_ZeroDownloads()
    {
        FakeStorage storage = new();
        storage.AddCached(s_avatar);
        AvatarBytesHydrator hydrator = new(storage, new SynchronousUIDispatcher());
        TaskCompletionSource<byte[]> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        hydrator.Request(s_avatar, b => tcs.TrySetResult(b));
        byte[] bytes = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.Equal<byte>([1, 2, 3], bytes);
        Assert.Equal(0, storage.DownloadCalls);
        Assert.True(hydrator.TryGet(s_avatar, out byte[]? memo));
        Assert.Equal(bytes, memo);
    }

    [Fact]
    public async Task MissingAvatar_DownloadedOnce_ForManyRequesters()
    {
        FakeStorage storage = new();
        AvatarBytesHydrator hydrator = new(storage, new SynchronousUIDispatcher());
        byte[]? room = null;
        byte[]? member = null;
        byte[]? friend = null;

        hydrator.Request(s_avatar, b => room = b);
        hydrator.Request(s_avatar, b => member = b);
        hydrator.Request(s_avatar, b => friend = b);

        _ = await WaitAsync(() => friend).ConfigureAwait(true);
        Assert.Equal(1, storage.DownloadCalls);
        Assert.NotNull(room);
        Assert.NotNull(member);

        // A late requester is served from the memo with no further download.
        byte[]? late = null;
        hydrator.Request(s_avatar, b => late = b);
        Assert.NotNull(late);
        Assert.Equal(1, storage.DownloadCalls);
    }

    [Fact]
    public async Task FailedDownload_CanRetryLater()
    {
        FakeStorage storage = new();
        storage.FailNextDownloads(1);
        AvatarBytesHydrator hydrator = new(storage, new SynchronousUIDispatcher());

        hydrator.Request(s_avatar, _ => Assert.Fail("failed load must not invoke callbacks"));
        await storage.FirstDownloadReturned.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        // A failed load never memoizes.
        Assert.False(hydrator.TryGet(s_avatar, out _));

        // The hydrator clears its pending entry slightly after the fake returns. A Request made before that joins
        // the failed load's waiter list and is dropped; the first Request after it starts the second download.
        byte[]? retried = null;
        DateTime deadline = DateTime.UtcNow.AddSeconds(10);
        while (storage.DownloadCalls < 2)
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("Retry download was not started in time.");
            }

            hydrator.Request(s_avatar, b => retried = b);
            await Task.Delay(10).ConfigureAwait(true);
        }

        byte[] retriedBytes = await WaitAsync(() => retried).ConfigureAwait(true);
        Assert.Equal(2, storage.DownloadCalls);
        Assert.Equal<byte>([9, 9, 9], retriedBytes);
    }

    [Fact]
    public async Task RoomList_ItemReceivesAvatarBytes_WhenRoomHasAvatarObjectId()
    {
        (IWorkspaceSession session, FakeStorage storage) = this.CreateSession();
        WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), _loc, new InMemoryFilePickerService(), _time);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);

            ConversationListItemViewModel item = vm.Conversations[0].RoomId == s_roomA ? vm.Conversations[0] : vm.Conversations[1];
            byte[] bytes = await WaitAsync(() => item.AvatarBytes).ConfigureAwait(true);

            Assert.Equal(s_avatar, item.AvatarObjectId);
            Assert.Equal<byte>([9, 9, 9], bytes);
            Assert.Equal(1, storage.DownloadCalls);
        }
    }

    [Fact]
    public async Task SelectingRoomTwice_DoesNotDownloadActiveRoomAvatarTwice()
    {
        (IWorkspaceSession session, FakeStorage storage) = this.CreateSession();
        WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), _loc, new InMemoryFilePickerService(), _time);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SelectRoomAsync(s_roomA).ConfigureAwait(true);
            _ = await WaitAsync(() => vm.ActiveRoomAvatarBytes).ConfigureAwait(true);
            await vm.SelectRoomAsync(s_roomB).ConfigureAwait(true);
            await vm.SelectRoomAsync(s_roomA).ConfigureAwait(true);

            Assert.NotNull(vm.ActiveRoomAvatarBytes);
            Assert.Equal(1, storage.DownloadCalls);
        }
    }

    private static ServerAccountDescriptor CreateAccount()
        => new()
        {
            ScopeKey = "0123456789abcdef",
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            },
            OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
            OrganizationName = "Organization",
            OrganizationSlug = "organization",
            MemberId = s_sender,
            DisplayName = "Tôi",
        };

    private (IWorkspaceSession Session, FakeStorage Storage) CreateSession()
    {
        FakeStorage storage = new();
        DateTimeOffset now = new(2026, 12, 18, 13, 0, 0, TimeSpan.Zero);
        ConversationRoomItem[] rooms =
        [
            new ConversationRoomItem
            {
                RoomId = s_roomA,
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = "kênh-a",
                LastSeq = 0,
                LastActivityAtUtc = now,
                AvatarObjectId = s_avatar,
            },
            new ConversationRoomItem
            {
                RoomId = s_roomB,
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = "kênh-b",
                LastSeq = 0,
                LastActivityAtUtc = now.AddMinutes(-5),
            },
        ];

        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
        _ = session.Account.Returns(CreateAccount());
        _ = session.DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => storage.DownloadObjectBytesAsync(call.ArgAt<Guid>(0), call.ArgAt<CancellationToken>(1)));
        _ = session.IsObjectCachedLocally(Arg.Any<Guid>()).Returns(call => storage.IsObjectCachedLocally(call.ArgAt<Guid>(0)));
        _ = session.TryReadCachedObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => storage.TryReadCachedObjectBytesAsync(call.ArgAt<Guid>(0), call.ArgAt<CancellationToken>(1)));

        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
        _ = session.LoadCachedLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadDraftsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(new Dictionary<Guid, RoomDraftState>()));
        _ = session.LoadSavedAttachmentPathsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>()));
        _ = session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
        _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadQuickRepliesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new LoadQuickRepliesResult(Nx.Contracts.Common.OpStatus.Ok, [])));
        _ = session.LoadLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadOmnichannelLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        return (session, storage);
    }
}
