// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Rooms;

/// <summary>What happens to a room while a load of it is on its way: the first one, or a later one.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomFirstLoadPushTests
{
    private static readonly Guid s_roomA = Guid.Parse("01930000-0000-7000-8000-00000000a001");
    private static readonly Guid s_roomB = Guid.Parse("01930000-0000-7000-8000-00000000a002");
    private static readonly Guid s_sender = Guid.Parse("01930000-0000-7000-8000-00000000b001");
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 13, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(s_now);
    private readonly LocalizationService _loc = new();
    private readonly ChatMessageItem _first = Message(1, "b một");
    private readonly ChatMessageItem _second = Message(2, "b hai");
    private TaskCompletionSource<IReadOnlyList<ChatMessageItem>> _load = new();
    private IReadOnlyList<ChatMessageItem> _disk;

    public RoomFirstLoadPushTests() => _disk = [_first, _second];

    [Fact]
    public async Task PushDuringLoad_AfterDiskRows_Stays()
    {
        ChatMessageItem push = Message(3, "đẩy");

        await this.RunAsync(async (vm, session) =>
        {
            Task open = vm.SelectRoomAsync(s_roomB);
            Push(session, push);
            _load.SetResult(_disk);
            await open.ConfigureAwait(true);

            Assert.Equal([_first.MessageId, _second.MessageId, push.MessageId], Ids(vm));
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task PushDuringFailedLoad_NoRowDisappears()
    {
        ChatMessageItem push = Message(3, "đẩy");

        await this.RunAsync(async (vm, session) =>
        {
            _ = session.LastMessageLoadFailed(s_roomB).Returns(true);
            Task open = vm.SelectRoomAsync(s_roomB);
            Push(session, push);
            // An overseen room answers a failure with nothing at all.
            _load.SetResult([]);
            await open.ConfigureAwait(true);

            Assert.Equal([_first.MessageId, _second.MessageId, push.MessageId], Ids(vm));
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EditPushedDuringLoad_IsNotOverwritten(bool loadFailed)
    {
        await this.RunAsync(async (vm, session) =>
        {
            _ = session.LastMessageLoadFailed(s_roomB).Returns(loadFailed);
            Task open = vm.SelectRoomAsync(s_roomB);
            Push(session, _second with { Body = "b hai đã sửa", ModSeq = 7 });
            _load.SetResult(_disk);
            await open.ConfigureAwait(true);

            Assert.Equal("b hai đã sửa", Row(vm, _second.MessageId).Message.Body);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task PictureDuringLoad_StaysInTheOpenViewer()
    {
        ChatMessageItem picture = Message(3, string.Empty) with
        {
            Attachment = new ChatAttachmentPreview
            {
                ObjectId = Guid.CreateVersion7(),
                FileName = "anh.png",
                ContentType = "image/png",
                IsImage = true,
                ImageBytes = [1],
                FileSizeLabel = "1 KB",
                PreviewTitle = "anh.png",
                PreviewSummary = string.Empty,
            },
        };

        await this.RunAsync(async (vm, session) =>
        {
            Task open = vm.SelectRoomAsync(s_roomB);
            Push(session, picture);
            vm.MessageTimeline.OpenPhotoViewer(picture.MessageId);
            _load.SetResult(_disk);
            await open.ConfigureAwait(true);

            Assert.True(vm.MessageTimeline.PhotoViewer.IsOpen);
            Assert.Equal(picture.MessageId, Assert.Single(vm.MessageTimeline.PhotoViewer.AllPhotos).MessageId);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task PushBeforeDiskRead_StaysAndDoesNotComeBackAfterAClear()
    {
        ChatMessageItem push = Message(3, "đẩy");

        await this.RunAsync(async (vm, session) =>
        {
            Push(session, push);
            Task open = vm.SelectRoomAsync(s_roomB);
            _load.SetResult(_disk);
            await open.ConfigureAwait(true);
            Assert.Equal([_first.MessageId, _second.MessageId, push.MessageId], Ids(vm));

            await vm.Room.RoomActions.ClearHistoryCommand.ThenConfirmAsync(vm.Room.RoomActions.Confirmation).ConfigureAwait(true);
            await vm.SelectRoomAsync(s_roomA).ConfigureAwait(true);
            await vm.SelectRoomAsync(s_roomB).ConfigureAwait(true);

            Assert.Empty(Ids(vm));
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task PushBeforeDiskRead_AlsoOnDisk_StaysWhenThePageLacksIt()
    {
        ChatMessageItem push = Message(3, "đẩy");
        IReadOnlyList<ChatMessageItem> page = _disk;
        _disk = [.. page, push];

        await this.RunAsync(async (vm, session) =>
        {
            Push(session, push);
            Task open = vm.SelectRoomAsync(s_roomB);
            _load.SetResult(page);
            await open.ConfigureAwait(true);

            Assert.Equal([_first.MessageId, _second.MessageId, push.MessageId], Ids(vm));
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task EditPushedBeforeDiskRead_IsNotOverwritten()
    {
        await this.RunAsync(async (vm, session) =>
        {
            _ = session.LastMessageLoadFailed(s_roomB).Returns(true);
            Push(session, _second with { Body = "b hai đã sửa", ModSeq = 7 });
            Task open = vm.SelectRoomAsync(s_roomB);
            _load.SetResult(_disk);
            await open.ConfigureAwait(true);

            Assert.Equal("b hai đã sửa", Row(vm, _second.MessageId).Message.Body);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task RecallDuringLoad_DoesNotComeBack()
    {
        await this.RunAsync(async (vm, session) =>
        {
            Task open = vm.SelectRoomAsync(s_roomB);
            Push(session, _second with { Body = string.Empty, IsRecalled = true, ModSeq = 7 });
            _load.SetResult(_disk);
            await open.ConfigureAwait(true);

            Assert.True(Row(vm, _second.MessageId).IsRecalled);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeletedForMeDuringLoad_DoesNotComeBack(bool loadFailed)
    {
        await this.RunAsync(async (vm, session) =>
        {
            _ = session.LastMessageLoadFailed(s_roomB).Returns(loadFailed);
            Task open = vm.SelectRoomAsync(s_roomB);
            Row(vm, _second.MessageId).DeleteForMeCommand.Execute(null);
            // The server answered before it was told of the removal.
            _load.SetResult(_disk);
            await open.ConfigureAwait(true);

            Assert.Equal([_first.MessageId], Ids(vm));
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task HistoryClearedDuringLoad_StaysCleared(bool firstVisit, bool loadFailed)
    {
        IReadOnlyList<ChatMessageItem> page = _disk;
        _disk = firstVisit ? [] : page;

        await this.RunAsync(async (vm, session) =>
        {
            _ = session.LastMessageLoadFailed(s_roomB).Returns(loadFailed);
            Task open = vm.SelectRoomAsync(s_roomB);
            await vm.Room.RoomActions.ClearHistoryCommand.ThenConfirmAsync(vm.Room.RoomActions.Confirmation).ConfigureAwait(true);
            _load.SetResult(page);
            await open.ConfigureAwait(true);

            Assert.Empty(Ids(vm));
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task HistoryClearedDuringDiskRead_StaysCleared()
    {
        TaskCompletionSource<IReadOnlyList<ChatMessageItem>> disk = new();

        await this.RunAsync(async (vm, session) =>
        {
            _ = session.LoadCachedMessagesAsync(s_roomB, Arg.Any<CancellationToken>()).Returns(disk.Task);
            Task open = vm.SelectRoomAsync(s_roomB);
            await vm.Room.RoomActions.ClearHistoryCommand.ThenConfirmAsync(vm.Room.RoomActions.Confirmation).ConfigureAwait(true);
            disk.SetResult(_disk);
            _load.SetResult(_disk);
            await open.ConfigureAwait(true);

            Assert.Empty(Ids(vm));
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task ExpiredDuringFailedLoad_DoesNotStay()
    {
        _disk = [_first, _second with { ExpiresAtUtc = s_now.AddMinutes(1) }];

        await this.RunAsync(async (vm, session) =>
        {
            _ = session.LastMessageLoadFailed(s_roomB).Returns(true);
            Task open = vm.SelectRoomAsync(s_roomB);
            Assert.Equal([_first.MessageId, _second.MessageId], Ids(vm));
            _time.Advance(TimeSpan.FromMinutes(2));
            // The timer fires during the load: the row is gone while the answer is still awaited.
            await UntilAsync(() => Ids(vm).Count == 1).ConfigureAwait(true);
            Assert.False(open.IsCompleted);
            _load.SetResult([]);
            await open.ConfigureAwait(true);

            Assert.Equal([_first.MessageId], Ids(vm));
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RoomSwitchedDuringLoad_RowsGoToTheirOwnRoom(bool pushed)
    {
        ChatMessageItem push = Message(3, "đẩy");

        await this.RunAsync(async (vm, session) =>
        {
            Task open = vm.SelectRoomAsync(s_roomB);
            await vm.SelectRoomAsync(s_roomA).ConfigureAwait(true);
            if (pushed)
            {
                Push(session, push);
            }

            _load.SetResult(_disk);
            await open.ConfigureAwait(true);
            Assert.Empty(Ids(vm));

            await vm.SelectRoomAsync(s_roomB).ConfigureAwait(true);

            Assert.Equal(pushed ? [_first.MessageId, _second.MessageId, push.MessageId] : [_first.MessageId, _second.MessageId], Ids(vm));
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task RoomOpenedAgainDuringDiskRead_SecondReadDoesNotReplaceTheRows()
    {
        TaskCompletionSource<IReadOnlyList<ChatMessageItem>> early = new();
        TaskCompletionSource<IReadOnlyList<ChatMessageItem>> late = new();
        ChatMessageItem push = Message(3, "đẩy");

        await this.RunAsync(async (vm, session) =>
        {
            _ = session.LoadCachedMessagesAsync(s_roomB, Arg.Any<CancellationToken>()).Returns(early.Task, late.Task);
            Task first = vm.SelectRoomAsync(s_roomB);
            await vm.SelectRoomAsync(s_roomA).ConfigureAwait(true);
            Task second = vm.SelectRoomAsync(s_roomB);
            early.SetResult(_disk);
            Push(session, push);
            late.SetResult(_disk);
            _load.SetResult(_disk);
            await first.ConfigureAwait(true);
            await second.ConfigureAwait(true);

            Assert.Equal([_first.MessageId, _second.MessageId, push.MessageId], Ids(vm));
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FirstVisit_PushesDuringLoad_JoinThePage(bool loadFailed)
    {
        IReadOnlyList<ChatMessageItem> page = _disk;
        _disk = [];
        ChatMessageItem push = Message(3, "đẩy");

        await this.RunAsync(async (vm, session) =>
        {
            _ = session.LastMessageLoadFailed(s_roomB).Returns(loadFailed);
            Task open = vm.SelectRoomAsync(s_roomB);
            Push(session, _second with { Body = "b hai đã sửa", ModSeq = 7 });
            Push(session, push);
            _load.SetResult(page);
            await open.ConfigureAwait(true);

            Assert.Equal([_first.MessageId, _second.MessageId, push.MessageId], Ids(vm));
            Assert.Equal("b hai đã sửa", Row(vm, _second.MessageId).Message.Body);
            Assert.Equal(0, vm.MessageTimeline.FloatingNewMessageCount);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PushThenClear_OnARoomNotLoadedYet_StaysCleared(bool duringDiskRead)
    {
        TaskCompletionSource<IReadOnlyList<ChatMessageItem>> disk = new();
        IReadOnlyList<ChatMessageItem> page = _disk;
        _disk = [];
        if (!duringDiskRead)
        {
            disk.SetResult([]);
        }

        await this.RunAsync(async (vm, session) =>
        {
            _ = session.LoadCachedMessagesAsync(s_roomB, Arg.Any<CancellationToken>()).Returns(disk.Task);
            Task open = vm.SelectRoomAsync(s_roomB);
            Push(session, Message(3, "đẩy"));
            await vm.Room.RoomActions.ClearHistoryCommand.ThenConfirmAsync(vm.Room.RoomActions.Confirmation).ConfigureAwait(true);
            _ = disk.TrySetResult([]);
            _load.SetResult(page);
            await open.ConfigureAwait(true);

            Assert.Empty(Ids(vm));
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChannelChangePushedDuringLoad_IsNotOverwritten(bool recalled)
    {
        await this.RunAsync(async (vm, session) =>
        {
            Task open = vm.SelectRoomAsync(s_roomB);
            Push(session, this.Changed(recalled));
            _load.SetResult(_disk);
            await open.ConfigureAwait(true);

            this.AssertChanged(vm, recalled);
        }).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChannelChangePushedDuringReload_IsNotOverwritten(bool recalled)
    {
        await this.RunAsync(async (vm, session) =>
        {
            Task reload = await this.BeginReloadAsync(vm).ConfigureAwait(true);
            Push(session, this.Changed(recalled));
            _load.SetResult(_disk);
            await reload.ConfigureAwait(true);

            this.AssertChanged(vm, recalled);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task DeletedForMeAfterTheRowsWereDropped_DoesNotComeBack()
    {
        TaskCompletionSource<OpStatus> hide = new();

        await this.RunAsync(async (vm, session) =>
        {
            _ = session.HideMessageForMeAsync(s_roomB, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(hide.Task);
            Task open = vm.SelectRoomAsync(s_roomB);
            Row(vm, _second.MessageId).DeleteForMeCommand.Execute(null);
            await vm.SelectRoomAsync(s_roomA).ConfigureAwait(true);
            // Drops the rows of every room but the open one; the server answers the removal only then.
            await vm.SyncWorkspaceAsync().ConfigureAwait(true);
            hide.SetResult(OpStatus.Ok);
            _load.SetResult(_disk);
            await open.ConfigureAwait(true);
            await vm.SelectRoomAsync(s_roomB).ConfigureAwait(true);

            Assert.Equal([_first.MessageId], Ids(vm));
        }).ConfigureAwait(true);
    }

    [SingleThreadFact]
    public async Task ReloadOfARoomNotLoadedYet_CountsNothingAsNewBelow()
    {
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> rooms = new();
        Guid clientMessageId = Guid.CreateVersion7();
        ChatMessageItem unsent = Message(3, "chờ gửi") with
        {
            MessageId = clientMessageId,
            ClientMessageId = clientMessageId,
            RoomId = s_roomA,
            RoomSeq = 0,
            IsMine = true,
            DeliveryState = MessageDeliveryState.NotConfirmed,
        };
        ChatMessageItem theirs = Message(1, "a một") with { RoomId = s_roomA };
        IWorkspaceSession session = this.CreateSession();
        IReadOnlyList<ConversationRoomItem> listed = await session.LoadRoomsAsync(CancellationToken.None).ConfigureAwait(true);
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(rooms.Task);
        IReadOnlyList<KeptMessage> kept = [new KeptMessage(new OutgoingMessage(s_roomA, clientMessageId, "chờ gửi"), unsent, 1)];
        _ = session.LoadKeptMessagesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(kept));
        IReadOnlyList<ChatMessageItem> page = [theirs];
        _ = session.LoadMessagesAsync(s_roomA, Arg.Any<CancellationToken>()).Returns(Task.FromResult(page));
        WorkspaceViewModel vm = new(session, new SingleThreadUIDispatcher(), _loc, new InMemoryFilePickerService(), _time);
        await using (vm.ConfigureAwait(true))
        {
            // Room A is opened from the cache with nothing on disk, and loaded once the list has answered.
            Task start = vm.InitializeAsync();
            Assert.Equal(s_roomA, vm.Room.ActiveRoomId);
            vm.MessageTimeline.IsAtBottom = false;
            rooms.SetResult(listed);
            await start.ConfigureAwait(true);

            Assert.Equal([theirs.MessageId, clientMessageId], Ids(vm));
            Assert.Equal(0, vm.MessageTimeline.FloatingNewMessageCount);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeletedForMeDuringReload_DoesNotComeBack(bool loadFailed)
    {
        await this.RunAsync(async (vm, session) =>
        {
            Task reload = await this.BeginReloadAsync(vm).ConfigureAwait(true);
            _ = session.LastMessageLoadFailed(s_roomB).Returns(loadFailed);
            Row(vm, _second.MessageId).DeleteForMeCommand.Execute(null);
            _load.SetResult(_disk);
            await reload.ConfigureAwait(true);

            Assert.Equal([_first.MessageId], Ids(vm));
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task HistoryClearedDuringReload_StaysCleared()
    {
        await this.RunAsync(async (vm, _) =>
        {
            Task reload = await this.BeginReloadAsync(vm).ConfigureAwait(true);
            await vm.Room.RoomActions.ClearHistoryCommand.ThenConfirmAsync(vm.Room.RoomActions.Confirmation).ConfigureAwait(true);
            _load.SetResult(_disk);
            await reload.ConfigureAwait(true);

            Assert.Empty(Ids(vm));
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task HistoryClearedDuringCaughtUpRead_StaysCleared()
    {
        TaskCompletionSource<IReadOnlyList<ChatMessageItem>> caughtUp = new();

        await this.RunAsync(async (vm, session) =>
        {
            _load.SetResult(_disk);
            await vm.SelectRoomAsync(s_roomB).ConfigureAwait(true);
            _ = session.LoadCachedMessagesAsync(s_roomB, Arg.Any<CancellationToken>()).Returns(caughtUp.Task);
            session.OmnichannelMessagesCaughtUp += Raise.Event<Action<Guid>>(s_roomB);
            await vm.Room.RoomActions.ClearHistoryCommand.ThenConfirmAsync(vm.Room.RoomActions.Confirmation).ConfigureAwait(true);
            caughtUp.SetResult(_disk);

            Assert.Empty(Ids(vm));
        }).ConfigureAwait(true);
    }

    // Room B is open and loaded; it is loaded again, and the answer waits for the test.
    private async Task<Task> BeginReloadAsync(WorkspaceViewModel vm)
    {
        _load.SetResult(_disk);
        await vm.SelectRoomAsync(s_roomB).ConfigureAwait(true);
        _load = new TaskCompletionSource<IReadOnlyList<ChatMessageItem>>();
        Task reload = vm.SyncWorkspaceAsync();
        Assert.False(reload.IsCompleted);
        return reload;
    }

    // A customer conversation orders its changes by ChangeSeq; its ModSeq is zero.
    private ChatMessageItem Changed(bool recalled)
        => recalled
            ? _second with { Body = string.Empty, IsRecalled = true, ChangeSeq = 7 }
            : _second with { Body = "b hai đã sửa", ChangeSeq = 7 };

    private void AssertChanged(WorkspaceViewModel vm, bool recalled)
    {
        ChatMessageItem row = Row(vm, _second.MessageId).Message;
        Assert.Equal(recalled, row.IsRecalled);
        Assert.Equal(recalled ? string.Empty : "b hai đã sửa", row.Body);
    }

    private static async Task UntilAsync(Func<bool> done)
    {
        using CancellationTokenSource bound = new(TimeSpan.FromSeconds(30));
        while (!done())
        {
            // A failed assertion, not a cancelled task: the context's RunAsync never completes on a cancelled one.
            Assert.False(bound.IsCancellationRequested, "The timer did not take the row during the load.");
            await Task.Delay(10).ConfigureAwait(true);
        }
    }

    private static void Push(IWorkspaceSession session, ChatMessageItem message)
        => session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(message);

    private static MessageEntryViewModel Row(WorkspaceViewModel vm, Guid messageId)
        => vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(m => m.MessageId == messageId);

    private static List<Guid> Ids(WorkspaceViewModel vm)
        => [.. vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Select(m => m.MessageId)];

    private static ChatMessageItem Message(long seq, string body)
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = s_roomB,
            RoomSeq = seq,
            SenderId = s_sender,
            SenderName = "Đồng nghiệp",
            Body = body,
            CreatedAtUtc = s_now.AddMinutes(seq - 10),
        };

    private static ConversationRoomItem Room(Guid roomId, string title, DateTimeOffset at)
        => new()
        {
            RoomId = roomId,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = title,
            LastSeq = 2,
            LastActivityAtUtc = at,
        };

    // Room A is open; room B is not loaded, and its network load answers only when the test says so.
    // All of it runs on one thread, as on the UI thread of the app: the continuations of two loads never run side by side.
    private async Task RunAsync(Func<WorkspaceViewModel, IWorkspaceSession, Task> test)
    {
        using SingleThreadContext context = new();
        _ = await context.RunAsync(async () =>
        {
            IWorkspaceSession session = this.CreateSession();
            WorkspaceViewModel vm = new(session, new SingleThreadUIDispatcher(), _loc, new InMemoryFilePickerService(), _time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                Assert.Equal(s_roomA, vm.Room.ActiveRoomId);
                await test(vm, session).ConfigureAwait(true);
            }

            return true;
        }).ConfigureAwait(true);
    }

    private IWorkspaceSession CreateSession()
    {
        IReadOnlyList<ConversationRoomItem> rooms = [Room(s_roomA, "kênh-a", s_now), Room(s_roomB, "kênh-b", s_now.AddMinutes(-5))];
        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
        _ = session.Account.Returns(new ServerAccountDescriptor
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
        });
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(rooms));
        _ = session.LoadCachedLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadDraftsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(new Dictionary<Guid, RoomDraftState>()));
        _ = session.LoadSavedAttachmentPathsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>()));
        _ = session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult(call.ArgAt<Guid>(0) == s_roomB ? _disk : []));
        _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => call.ArgAt<Guid>(0) == s_roomB ? _load.Task : Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadQuickRepliesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new LoadQuickRepliesResult(OpStatus.Ok, [])));
        _ = session.LoadLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        _ = session.LoadChannelAccountNoticesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChannelAccountNoticeItem>>([]));
        _ = session.LoadOmnichannelLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.ClearRoomHistoryAsync(s_roomB, Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Ok));
        _ = session.HideMessageForMeAsync(s_roomB, Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(OpStatus.Ok));
        return session;
    }
}
