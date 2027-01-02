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
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Rooms;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomOpenAfterPushTests
{
    private static readonly Guid s_roomA = Guid.Parse("01930000-0000-7000-8000-00000000a001");
    private static readonly Guid s_roomB = Guid.Parse("01930000-0000-7000-8000-00000000a002");
    private static readonly Guid s_sender = Guid.Parse("01930000-0000-7000-8000-00000000b001");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
    private readonly LocalizationService _loc = new();

    [Fact]
    public async Task OpenNeverOpenedRoom_ReadsLocalStoreThenDeltaSyncOnce()
    {
        SeedData seed = Seed();
        IWorkspaceSession session = this.CreateSession(seed, Task.FromResult(seed.Rooms));
        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SelectRoomAsync(s_roomB).ConfigureAwait(true);

            _ = await session.Received(1).LoadCachedMessagesAsync(s_roomB, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await session.Received(1).LoadMessagesAsync(s_roomB, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.Equal(StoredIds(seed, s_roomB), Ids(vm));
        }
    }

    [Fact]
    public async Task ReopenLoadedRoom_DoesNotReadStoreOrSyncAgain()
    {
        SeedData seed = Seed();
        IWorkspaceSession session = this.CreateSession(seed, Task.FromResult(seed.Rooms));
        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SelectRoomAsync(s_roomB).ConfigureAwait(true);
            await vm.SelectRoomAsync(s_roomA).ConfigureAwait(true);
            await vm.SelectRoomAsync(s_roomB).ConfigureAwait(true);

            _ = await session.Received(1).LoadCachedMessagesAsync(s_roomB, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await session.Received(1).LoadMessagesAsync(s_roomB, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task PushToLoadedActiveRoom_AppendsWithoutLoading()
    {
        SeedData seed = Seed();
        IWorkspaceSession session = this.CreateSession(seed, Task.FromResult(seed.Rooms));
        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            Assert.Equal(s_roomA, vm.Room.ActiveRoomId);
            int before = session.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IWorkspaceSession.LoadMessagesAsync)
                && (Guid)c.GetArguments()[0]! == s_roomA);
            ChatMessageItem push = Message(s_roomA, 3, "mới", _time.GetUtcNow());

            session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(push);

            Assert.Equal(push.MessageId, Ids(vm).Last());
            int after = session.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IWorkspaceSession.LoadMessagesAsync)
                && (Guid)c.GetArguments()[0]! == s_roomA);
            Assert.Equal(before, after);
        }
    }

    [Fact]
    public async Task SyncWorkspace_ClearsLoadedState_AndRefetchesActiveRoom()
    {
        SeedData seed = Seed();
        IWorkspaceSession session = this.CreateSession(seed, Task.FromResult(seed.Rooms));
        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            int before = CountLoads(session, s_roomA);

            await vm.SyncWorkspaceAsync().ConfigureAwait(true);

            Assert.Equal(before + 1, CountLoads(session, s_roomA));
        }
    }

    [Fact]
    public async Task PushToNeverOpenedRoom_ThenOpen_ShowsHistoryAndPush()
    {
        SeedData seed = Seed();
        ChatMessageItem push = Message(s_roomB, 3, "đẩy", _time.GetUtcNow());
        IWorkspaceSession session = this.CreateSession(seed, Task.FromResult(seed.Rooms), network: [.. StoredMessages(seed, s_roomB), push]);
        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(push);
            await vm.SelectRoomAsync(s_roomB).ConfigureAwait(true);

            Assert.Equal([.. StoredIds(seed, s_roomB), push.MessageId], Ids(vm));
            _ = await session.Received(1).LoadCachedMessagesAsync(s_roomB, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            _ = await session.Received(1).LoadMessagesAsync(s_roomB, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task PushToNeverOpenedRoom_StoreMissingPush_StillShowsPushOnceInSeqOrder()
    {
        SeedData seed = Seed();
        ChatMessageItem push = Message(s_roomB, 3, "đẩy", _time.GetUtcNow());
        IWorkspaceSession session = this.CreateSession(seed, Task.FromResult(seed.Rooms));
        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(push);
            await vm.SelectRoomAsync(s_roomB).ConfigureAwait(true);

            Assert.Equal([.. StoredIds(seed, s_roomB), push.MessageId], Ids(vm));
        }
    }

    [Fact]
    public async Task PushToNeverOpenedRoom_StoreHasPush_NoDuplicate()
    {
        SeedData seed = Seed();
        ChatMessageItem push = Message(s_roomB, 3, "đẩy", _time.GetUtcNow());
        IWorkspaceSession session = this.CreateSession(seed, Task.FromResult(seed.Rooms), network: [.. StoredMessages(seed, s_roomB), push]);
        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(push);
            await vm.SelectRoomAsync(s_roomB).ConfigureAwait(true);

            _ = Assert.Single(Ids(vm), id => id == push.MessageId);
        }
    }

    [Fact]
    public async Task PushToNeverOpenedRoom_KeepsUnreadAndPreviewBeforeOpening()
    {
        SeedData seed = Seed();
        ChatMessageItem push = Message(s_roomB, 3, "đẩy", _time.GetUtcNow());
        IWorkspaceSession session = this.CreateSession(seed, Task.FromResult(seed.Rooms));
        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(push);

            ConversationListItemViewModel item = vm.ConversationList.Conversations.Single(c => c.RoomId == s_roomB);
            Assert.Equal(1, item.UnreadCount);
            Assert.Contains("đẩy", item.PreviewText, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task OpenRoomAfterReconnectResync_StillLoadsHistory()
    {
        SeedData seed = Seed();
        ChatMessageItem push = Message(s_roomB, 3, "đẩy", _time.GetUtcNow());
        IWorkspaceSession session = this.CreateSession(seed, Task.FromResult(seed.Rooms), network: [.. StoredMessages(seed, s_roomB), push]);
        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(push);
            await vm.SyncWorkspaceAsync().ConfigureAwait(true);
            await vm.SelectRoomAsync(s_roomB).ConfigureAwait(true);

            Assert.Equal([.. StoredIds(seed, s_roomB), push.MessageId], Ids(vm));
            _ = await session.Received(1).LoadMessagesAsync(s_roomB, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task PushToNeverOpenedRoom_EmptyStoreLoad_ThenHistoryCleared_StaysEmpty()
    {
        SeedData seed = Seed();
        ChatMessageItem push = Message(s_roomB, 3, "đẩy", _time.GetUtcNow());
        IWorkspaceSession session = this.CreateSession(seed, Task.FromResult(seed.Rooms));
        _ = session.LoadCachedMessagesAsync(s_roomB, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadMessagesAsync(s_roomB, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.RoomPreferences.ClearRoomHistoryAsync(s_roomB, Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Contracts.Common.OpStatus.Ok));
        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(push);
            await vm.SelectRoomAsync(s_roomB).ConfigureAwait(true);
            Assert.Equal([push.MessageId], Ids(vm));

            await vm.Room.RoomActions.ClearHistoryCommand.ThenConfirmAsync(vm.Room.RoomActions.Confirmation).ConfigureAwait(true);

            Assert.Empty(Ids(vm));
        }
    }

    [Fact]
    public async Task PushToNeverOpenedRoom_FirstLoadThenNetworkReplace_KeepsPushedRow()
    {
        SeedData seed = Seed();
        ChatMessageItem push = Message(s_roomB, 3, "đẩy", _time.GetUtcNow());
        IWorkspaceSession session = this.CreateSession(seed, Task.FromResult(seed.Rooms));
        WorkspaceViewModel vm = this.Create(session);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(push);
            await vm.SelectRoomAsync(s_roomB).ConfigureAwait(true);

            // Cache-first read and network replace both lack the push; it must survive both.
            Assert.Equal(push.MessageId, Ids(vm).Last());
            _ = await session.Received(1).LoadMessagesAsync(s_roomB, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    private static int CountLoads(IWorkspaceSession session, Guid roomId)
        => session.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IWorkspaceSession.LoadMessagesAsync)
            && (Guid)c.GetArguments()[0]! == roomId);

    private static List<Guid> Ids(WorkspaceViewModel vm)
        => [.. vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Select(m => m.MessageId)];

    private static List<ChatMessageItem> StoredMessages(SeedData seed, Guid roomId)
        => [.. seed.Messages.Where(m => m.RoomId == roomId).OrderBy(m => m.RoomSeq)];

    private static List<Guid> StoredIds(SeedData seed, Guid roomId)
        => [.. StoredMessages(seed, roomId).Select(m => m.MessageId)];

    private WorkspaceViewModel Create(IWorkspaceSession session)
        => new(session, new FakeSynchronousUIDispatcher(), _loc, new FakeFilePickerService(), _time);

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

    private static SeedData Seed()
    {
        DateTimeOffset now = new(2026, 12, 18, 13, 0, 0, TimeSpan.Zero);
        ConversationRoomItem[] rooms =
        [
            new ConversationRoomItem
            {
                RoomId = s_roomA,
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = "kênh-a",
                LastSeq = 2,
                LastActivityAtUtc = now,
            },
            new ConversationRoomItem
            {
                RoomId = s_roomB,
                Section = WorkspaceSection.InternalChat,
                Kind = ConversationKind.PublicChannel,
                Title = "kênh-b",
                LastSeq = 2,
                LastActivityAtUtc = now.AddMinutes(-5),
            },
        ];
        ChatMessageItem[] messages =
        [
            Message(s_roomA, 1, "xin chào", now.AddMinutes(-2)),
            Message(s_roomA, 2, "đã nhận", now.AddMinutes(-1)),
            Message(s_roomB, 1, "b một", now.AddMinutes(-6)),
            Message(s_roomB, 2, "b hai", now.AddMinutes(-5)),
        ];
        return new SeedData(rooms, messages);
    }

    private static ChatMessageItem Message(Guid roomId, long seq, string body, DateTimeOffset at)
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = roomId,
            RoomSeq = seq,
            SenderId = s_sender,
            SenderName = "Đồng nghiệp",
            Body = body,
            CreatedAtUtc = at,
        };

    /// <summary>Session whose cached methods return seeded data and whose network room list is test-controlled.</summary>
    private IWorkspaceSession CreateSession(SeedData seed, Task<IReadOnlyList<ConversationRoomItem>> networkRooms, IReadOnlyList<ChatMessageItem>? network = null)
    {
        IWorkspaceSession session = TestSessions.Substitute();
        _ = session.Account.Returns(CreateAccount());

        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(seed.Rooms));
        _ = session.LoadCachedLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadDraftsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(new Dictionary<Guid, RoomDraftState>()));
        _ = session.LoadSavedAttachmentPathsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>()));
        _ = session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<ChatMessageItem>>(
                [.. seed.Messages.Where(m => m.RoomId == call.ArgAt<Guid>(0))]));
        _ = session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));

        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(networkRooms);
        _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<ChatMessageItem>>(
                [.. (network ?? seed.Messages).Where(m => m.RoomId == call.ArgAt<Guid>(0))]));
        _ = session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.QuickReplies.LoadQuickRepliesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new LoadQuickRepliesResult(Contracts.Common.OpStatus.Ok, [])));
        _ = session.Labels.LoadLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ContactsSnapshot()));
        _ = session.ChannelAccounts.LoadChannelAccountNoticesAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChannelAccountNoticeItem>>([]));
        _ = session.Tags.LoadLabelsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        return session;
    }

    private sealed record SeedData(IReadOnlyList<ConversationRoomItem> Rooms, IReadOnlyList<ChatMessageItem> Messages);
}
