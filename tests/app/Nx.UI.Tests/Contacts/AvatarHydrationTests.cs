// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Pictures;
using Xunit;

namespace Nx.UI.Tests.Contacts;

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
        private readonly TaskCompletionSource _firstDownloadStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource<byte[]?>? _held;

        public Task FirstDownloadStarted => _firstDownloadStarted.Task;

        /// <summary>Makes the next download wait until <see cref="CompleteHeld"/>, so callers can pile up on one pending load.</summary>
        public void HoldNextDownload() => _held = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);

        public void CompleteHeld(byte[]? bytes) => _held!.SetResult(bytes);

        public int DownloadCalls => Volatile.Read(ref _downloadCalls);

        public void AddCached(Guid id) => _ = _cached.Add(id);

        public void FailNextDownloads(int count) => _failuresRemaining = count;

        public Task<byte[]?> DownloadObjectBytesAsync(Guid objectId, CancellationToken ct = default)
        {
            _ = Interlocked.Increment(ref _downloadCalls);
            _ = _firstDownloadStarted.TrySetResult();
            TaskCompletionSource<byte[]?>? held = _held;
            if (held is not null)
            {
                return held.Task;
            }

            if (_failuresRemaining > 0)
            {
                _failuresRemaining--;
                return Task.FromResult<byte[]?>(null);
            }

            return Task.FromResult<byte[]?>([9, 9, 9]);
        }

        public bool IsObjectCachedLocally(Guid objectId) => _cached.Contains(objectId);

        public Task<byte[]?> TryReadCachedObjectBytesAsync(Guid objectId, CancellationToken ct = default)
            => Task.FromResult<byte[]?>(_cached.Contains(objectId) ? [1, 2, 3] : null);
    }

    /// <summary>Awaits the first non-null value of a byte-array property, signalled by <c>PropertyChanged</c> (no polling).</summary>
    private static async Task<byte[]> NextNonNullAsync(INotifyPropertyChanged source, string propertyName, Func<byte[]?> read)
    {
        TaskCompletionSource<byte[]> signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == propertyName && read() is { } value)
            {
                _ = signal.TrySetResult(value);
            }
        }

        source.PropertyChanged += OnChanged;
        try
        {
            // Subscribe first, then read: the value is either already set or its change event is still to come.
            byte[]? current = read();
            return current ?? await signal.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        }
        finally
        {
            source.PropertyChanged -= OnChanged;
        }
    }

    [Fact]
    public async Task CachedAvatar_ReadFromDisk_ZeroDownloads()
    {
        FakeStorage storage = new();
        storage.AddCached(s_avatar);
        AvatarBytesHydrator hydrator = new(storage, new FakeSynchronousUIDispatcher());
        TaskCompletionSource<byte[]> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        _ = hydrator.RequestAsync(s_avatar, b => tcs.TrySetResult(b));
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
        AvatarBytesHydrator hydrator = new(storage, new FakeSynchronousUIDispatcher());
        TaskCompletionSource<byte[]> room = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<byte[]> member = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<byte[]> friend = new(TaskCreationOptions.RunContinuationsAsynchronously);

        // Hold the single shared load until every requester has queued behind it.
        storage.HoldNextDownload();
        _ = hydrator.RequestAsync(s_avatar, b => room.TrySetResult(b));
        await storage.FirstDownloadStarted.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        _ = hydrator.RequestAsync(s_avatar, b => member.TrySetResult(b));
        _ = hydrator.RequestAsync(s_avatar, b => friend.TrySetResult(b));
        storage.CompleteHeld([9, 9, 9]);

        _ = await friend.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        _ = await room.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        _ = await member.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        Assert.Equal(1, storage.DownloadCalls);

        // A late requester is served from the memo with no further download.
        byte[]? late = null;
        _ = hydrator.RequestAsync(s_avatar, b => late = b);
        Assert.NotNull(late);
        Assert.Equal(1, storage.DownloadCalls);
    }

    [Fact]
    public async Task FailedDownload_CanRetryLater()
    {
        FakeStorage storage = new();
        storage.FailNextDownloads(1);
        AvatarBytesHydrator hydrator = new(storage, new FakeSynchronousUIDispatcher());

        Task failed = hydrator.RequestAsync(s_avatar, _ => Assert.Fail("failed load must not invoke callbacks"));
        await failed.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        // A failed load never memoizes.
        Assert.False(hydrator.TryGet(s_avatar, out _));
        Assert.Equal(1, storage.DownloadCalls);

        TaskCompletionSource<byte[]> retried = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task retry = hydrator.RequestAsync(s_avatar, b => retried.TrySetResult(b));
        await retry.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        byte[] retriedBytes = await retried.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        Assert.Equal(2, storage.DownloadCalls);
        Assert.Equal<byte>([9, 9, 9], retriedBytes);
    }

    [Fact]
    public async Task RequestAsync_JoinedRequesters_ShareOneLoadTask()
    {
        FakeStorage storage = new();
        AvatarBytesHydrator hydrator = new(storage, new FakeSynchronousUIDispatcher());
        TaskCompletionSource<byte[]> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<byte[]> second = new(TaskCreationOptions.RunContinuationsAsynchronously);

        storage.HoldNextDownload();
        Task a = hydrator.RequestAsync(s_avatar, b => first.TrySetResult(b));
        Task b2 = hydrator.RequestAsync(s_avatar, b => second.TrySetResult(b));
        Assert.False(a.IsCompleted);
        Assert.False(b2.IsCompleted);

        storage.CompleteHeld([9, 9, 9]);
        await a.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        await b2.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.Equal(1, storage.DownloadCalls);
        byte[] firstBytes = await first.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        byte[] secondBytes = await second.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        Assert.Equal<byte>([9, 9, 9], firstBytes);
        Assert.Equal<byte>([9, 9, 9], secondBytes);
    }

    [Fact]
    public async Task RequestAsync_MemoizedAvatar_ReturnsCompletedTask()
    {
        FakeStorage storage = new();
        AvatarBytesHydrator hydrator = new(storage, new FakeSynchronousUIDispatcher());
        await hydrator.RequestAsync(s_avatar, _ => { }).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        byte[]? got = null;
        Task memoized = hydrator.RequestAsync(s_avatar, b => got = b);

        Assert.True(memoized.IsCompletedSuccessfully);
        Assert.NotNull(got);
        Assert.Equal<byte>([9, 9, 9], got);
        Assert.Equal(1, storage.DownloadCalls);
    }

    [Fact]
    public async Task RoomList_ItemReceivesAvatarBytes_WhenRoomHasAvatarObjectId()
    {
        (IWorkspaceSession session, FakeStorage storage) = this.CreateSession();
        WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), _loc, new FakeFilePickerService(), _time);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);

            ConversationListItemViewModel item = vm.ConversationList.Conversations[0].RoomId == s_roomA ? vm.ConversationList.Conversations[0] : vm.ConversationList.Conversations[1];
            byte[] bytes = await NextNonNullAsync(item, nameof(item.AvatarBytes), () => item.AvatarBytes).ConfigureAwait(true);

            Assert.Equal(s_avatar, item.AvatarObjectId);
            Assert.Equal<byte>([9, 9, 9], bytes);
            Assert.Equal(1, storage.DownloadCalls);
        }
    }

    [Fact]
    public async Task SelectingRoomTwice_DoesNotDownloadActiveRoomAvatarTwice()
    {
        (IWorkspaceSession session, FakeStorage storage) = this.CreateSession();
        WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), _loc, new FakeFilePickerService(), _time);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SelectRoomAsync(s_roomA).ConfigureAwait(true);
            _ = await NextNonNullAsync(vm.Room, nameof(vm.Room.ActiveRoomAvatarBytes), () => vm.Room.ActiveRoomAvatarBytes).ConfigureAwait(true);
            await vm.SelectRoomAsync(s_roomB).ConfigureAwait(true);
            await vm.SelectRoomAsync(s_roomA).ConfigureAwait(true);

            Assert.NotNull(vm.Room.ActiveRoomAvatarBytes);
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

        IWorkspaceSession session = TestSessions.Substitute();
        _ = session.Account.Returns(CreateAccount());
        _ = session.Objects.DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => storage.DownloadObjectBytesAsync(call.ArgAt<Guid>(0), call.ArgAt<CancellationToken>(1)));
        _ = session.Objects.IsObjectCachedLocally(Arg.Any<Guid>()).Returns(call => storage.IsObjectCachedLocally(call.ArgAt<Guid>(0)));
        _ = session.Objects.TryReadCachedObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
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
        _ = session.QuickReplies.LoadQuickRepliesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new LoadQuickRepliesResult(Contracts.Common.OpStatus.Ok, [])));
        _ = session.Labels.LoadLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.Tags.LoadLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        return (session, storage);
    }
}
