// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Codec.Security.Hashing;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Chat.Board;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Host.Composition;
using Nx.Host.Configuration;
using Nx.Host.Tests.Fixtures;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Chat;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Omnichannel;
using Nx.Server.TestDoubles.Storage;
using Nx.Socket.Chat.Contacts;
using Nx.Socket.Chat.Labels;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection;
using Nx.Socket.Identity.Sessions;
using Xunit;

namespace Nx.Host.Tests.Chat;

[Collection("NxHostWebSocket")]
public sealed class ChatWebSocketIntegrationTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly InMemoryIdentityStore _identityStore = new();
    private readonly InMemoryChatStore _chatStore;
    private readonly InMemoryStorageObjectStore _storageStore = new();
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57330/ws/");
    private string _serverPublicKeyHex = string.Empty;

    private OrganizationId _organizationA;
    private OrganizationId _organizationB;
    private MemberId _aliceId;
    private MemberId _bobId;
    private MemberId _guestAId;
    private MemberId _malloryBId;

    public ChatWebSocketIntegrationTests() => _chatStore = new InMemoryChatStore(_time, _identityStore);

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-chat-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);


        _organizationA = OrganizationId.NewVersion7();
        _organizationB = OrganizationId.NewVersion7();
        _aliceId = MemberId.NewVersion7();
        _bobId = MemberId.NewVersion7();
        _guestAId = MemberId.NewVersion7();
        _malloryBId = MemberId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();

        await _identityStore.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _organizationA,
            Slug = "chat-a",
            Name = "Chat Organization A",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);

        await _identityStore.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _organizationB,
            Slug = "chat-b",
            Name = "Chat Organization B",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);

        await _identityStore.EnsureSystemRolesSeededAsync(_organizationA, SystemRoleCatalog.CreateSystemRoles(_organizationA, now)).ConfigureAwait(false);
        await _identityStore.EnsureSystemRolesSeededAsync(_organizationB, SystemRoleCatalog.CreateSystemRoles(_organizationB, now)).ConfigureAwait(false);

        await this.SeedMemberAsync(_organizationA, _aliceId, "alice@chata.vn", "Alice", OrganizationRole.Member, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, _bobId, "bob@chata.vn", "Bob", OrganizationRole.Member, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, _guestAId, "guest@chata.vn", "Guest A", OrganizationRole.Guest, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationB, _malloryBId, "mallory@chatb.vn", "Mallory", OrganizationRole.Owner, now).ConfigureAwait(false);

        ConnectionAuthThrottle authThrottle = new();

        HostOptions Options(ushort port) => new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            MaxConnections = 128,
        };

        (_runtime, _wsUri) = await TestHost.StartAsync(port => TestHost.Build(
            Options(port),
            NullLogger.Instance,
            realtime =>
            {
                TestPbkdf2Config.EnsureFastIterations();
                MemberPermissionResolver permissionResolver = new(_identityStore, _identityStore, _identityStore, realtime.Publisher, _time);
                MemberAccountService members = new(_identityStore, _identityStore, _identityStore, _identityStore, realtime.Publisher, _time, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), _identityStore);
                OrganizationRbacService rbac = new(_identityStore, _identityStore, permissionResolver, realtime.Publisher, _time);
                IdentitySessionService service = new(
                    _identityStore,
                    _identityStore,
                    _identityStore,
                    authThrottle,
                    permissionResolver,
                    realtime.Publisher,
                    _time,
                    NullLogger<IdentitySessionService>.Instance,
                    new InMemoryPushDeviceRegistry(),
                    _identityStore);
                IdentityServices identity = new()
                {
                    Sessions = service,
                    Members = members,
                    Rbac = rbac,
                    PermissionResolver = permissionResolver,
                    OnConnectionRemoved = authThrottle.ClearConnection,
                };

                return new HostServices
                {
                    Identity = identity,
                    Chat = ChatComposition.CreateChatServices(
                        new ChatStores
                        {
                            Rooms = _chatStore,
                            Timeline = _chatStore,
                            Labels = _chatStore,
                            Moderation = _chatStore,
                            Preferences = _chatStore,
                            Pins = _chatStore,
                            Mutations = _chatStore,
                            Reactions = _chatStore,
                            Administration = _chatStore,
                            Search = _chatStore,
                            Board = _chatStore,
                            DirectMessagePolicy = _chatStore,
                            SendPrecheck = new InMemorySendPrecheckStore(_chatStore, _chatStore, _identityStore),
                            Friendships = _chatStore,
                            Invitations = _chatStore,
                            Oversee = _chatStore,
                        },
                        _identityStore,
                        realtime.Publisher,
                        _time,
                        NullLogger.Instance,
                        new InMemoryStorageObjectStore(),
                        realtime.Presence),
                    Storage = new Nx.Application.Storage.StorageService(
                        _storageStore,
                        _chatStore,
                        _chatStore,
                        _identityStore,
                        new Nx.Infrastructure.Storage.HmacKeccakStorageTicketSigner("ws-test-storage-secret-2026"),
                        _time,
                        "http://127.0.0.1:8080",
                        new Nx.Application.Storage.MediaAccess(new InMemoryOmnichannelStore(), new InMemoryRoutingStore(new InMemoryOmnichannelStore(), _time)),
                        null, new Nx.Application.Storage.StorageQuota(new Nx.Server.TestDoubles.Storage.InMemoryStorageUsageStore(), TimeProvider.System, null)),
                };
            })).ConfigureAwait(false);

        _serverPublicKeyHex = Startup.GetServerPublicKeyHex();
    }

    public async Task DisposeAsync()
    {
        if (_runtime is not null)
        {
            await _runtime.Application.DeactivateAsync(CancellationToken.None).ConfigureAwait(false);
            await _runtime.DisposeAsync().ConfigureAwait(false);
        }

        if (!string.IsNullOrEmpty(_tempDir) && Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
                // Ignore temp cleanup races on Windows.
            }
        }
    }

    [Fact]
    public async Task StorageAndProfile_OverWebSocket_Succeeds()
    {
        SocketSession alice = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "sub-alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);

            Nx.Socket.Storage.ObjectUploadTicketOutcome upload = await alice.Storage.RequestObjectUploadTicketAsync(
                Nx.Contracts.Storage.StorageObjectPurpose.UserAvatar,
                roomId: Guid.Empty,
                originalFileName: "avatar.png",
                contentType: "image/png",
                sizeBytes: 256).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, upload.Status);
            Assert.NotEqual(Guid.Empty, upload.ObjectId);
            Assert.False(string.IsNullOrEmpty(upload.PresignTicket));

            OpStatus complete = await alice.Storage.CompleteObjectUploadAsync(upload.ObjectId).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, complete);

            Nx.Socket.Storage.ObjectDownloadTicketOutcome download = await alice.Storage.RequestObjectDownloadTicketAsync(upload.ObjectId).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, download.Status);
            Assert.False(string.IsNullOrEmpty(download.PresignTicket));

            (OpStatus profStatus, Nx.Socket.Identity.Members.MemberProfileSnapshot? profile) = await alice.Members.UpdateOwnProfileAsync(
                "Alice Updated",
                "Backend Engineer",
                MemberGender.Female,
                10,
                5,
                1994,
                "0911222333",
                Guid.Empty,
                Guid.Empty).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, profStatus);
            Assert.NotNull(profile);
            Assert.Equal("Alice Updated", profile.DisplayName);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task DirectRoom_LiveFanOut_MultiDeviceSync_InlineQuoteReply_AndIdempotency_WorkEndToEnd()
    {
        SocketSession alice1 = this.CreateClient();
        SocketSession alice2 = this.CreateClient();
        SocketSession bob = this.CreateClient();

        try
        {
            _ = await this.SignInAsync(alice1, "sub-alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(alice2, "sub-alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "sub-bob", "bob@chata.vn", "Bob", "chat-a").ConfigureAwait(true);

            ConcurrentQueue<ChatTimelinePush> alice1Timeline = new();
            ConcurrentQueue<ChatTimelinePush> alice2Timeline = new();
            ConcurrentQueue<ChatTimelinePush> bobTimeline = new();
            TaskCompletionSource<ChatRoomListPush> alice2JoinedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<ChatRoomListPush> bobJoinedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<ChatRoomListPush> alice2ReadTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<ChatTimelinePush> alice2Msg1Tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<ChatTimelinePush> bobMsg1Tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<ChatTimelinePush> alice1ReplyTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

            using IDisposable subA1T = alice1.Messages.SubscribeRoomTimeline(p =>
            {
                alice1Timeline.Enqueue(p);
                if (p.Message.RoomSeq == 2)
                {
                    _ = alice1ReplyTcs.TrySetResult(p);
                }
            });
            using IDisposable subA2T = alice2.Messages.SubscribeRoomTimeline(p =>
            {
                alice2Timeline.Enqueue(p);
                if (p.Message.RoomSeq == 1)
                {
                    _ = alice2Msg1Tcs.TrySetResult(p);
                }
            });
            using IDisposable subBobT = bob.Messages.SubscribeRoomTimeline(p =>
            {
                bobTimeline.Enqueue(p);
                if (p.Message.RoomSeq == 1)
                {
                    _ = bobMsg1Tcs.TrySetResult(p);
                }
            });
            using IDisposable subA2L = alice2.Rooms.SubscribeRoomListChanged(p =>
            {
                if (p.ChangeKind == RoomListChangeKind.Joined)
                {
                    _ = alice2JoinedTcs.TrySetResult(p);
                }
                else if (p.ChangeKind == RoomListChangeKind.ReadStateUpdated)
                {
                    _ = alice2ReadTcs.TrySetResult(p);
                }
            });
            using IDisposable subBobL = bob.Rooms.SubscribeRoomListChanged(p =>
            {
                if (p.ChangeKind == RoomListChangeKind.Joined)
                {
                    _ = bobJoinedTcs.TrySetResult(p);
                }
            });

            OpenRoomOutcome dm = await alice1.Rooms.OpenDirectRoomAsync(_bobId.Value).ConfigureAwait(true);
            Assert.True(dm.IsOk);

            ChatRoomListPush alice2JoinPush = await alice2JoinedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            ChatRoomListPush bobJoinPush = await bobJoinedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal(dm.RoomId, alice2JoinPush.RoomId);
            Assert.Equal(dm.RoomId, bobJoinPush.RoomId);

            Guid clientMsg1 = Guid.CreateVersion7();
            SendMessageOutcome sent1 = await alice1.Messages.SendMessageAsync(dm.RoomId, clientMsg1, "Xin chào Bob").ConfigureAwait(true);
            Assert.True(sent1.IsOk);
            Assert.Equal(1L, sent1.RoomSeq);

            ChatTimelinePush bobReceived = await bobMsg1Tcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            ChatTimelinePush alice2Received = await alice2Msg1Tcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal("Xin chào Bob", bobReceived.Message.Body);
            Assert.Equal(sent1.MessageId, alice2Received.Message.MessageId);

            // Idempotent retry on alice1 returns same ack and does NOT push a duplicate to bob or alice1.
            SendMessageOutcome retry1 = await alice1.Messages.SendMessageAsync(dm.RoomId, clientMsg1, "Xin chào Bob").ConfigureAwait(true);
            Assert.True(retry1.IsOk);
            Assert.Equal(sent1.MessageId, retry1.MessageId);
            Assert.Equal(1L, retry1.RoomSeq);

            // Bob sends inline quote-reply to Alice's message 1, mentioning Alice.
            SendMessageOutcome sent2 = await bob.Messages.SendMessageAsync(
                dm.RoomId,
                Guid.CreateVersion7(),
                "Chào Alice nhé!",
                replyToMessageId: sent1.MessageId,
                mentionIds: [_aliceId.Value]).ConfigureAwait(true);
            Assert.True(sent2.IsOk);
            Assert.Equal(2L, sent2.RoomSeq);

            ChatTimelinePush alice1ReplyPush = await alice1ReplyTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal(sent1.MessageId, alice1ReplyPush.Message.ReplyToMessageId);
            Assert.Equal([_aliceId.Value], alice1ReplyPush.Message.MentionIds);
            // Alice's sending device did not receive her own RoomSeq 1 push (MulticastExceptAsync).
            Assert.DoesNotContain(alice1Timeline, p => p.Message.RoomSeq == 1);
            _ = Assert.Single(bobTimeline);

            // Alice marks read up to seq 2 on device 1 -> device 2 receives ReadStateUpdated on m:.
            OpStatus readStatus = await alice1.Messages.MarkRoomReadAsync(dm.RoomId, 2L).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, readStatus);

            ChatRoomListPush readPush = await alice2ReadTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal(dm.RoomId, readPush.RoomId);
            Assert.Equal(2L, readPush.LastReadSeq);
            Assert.Equal(0, readPush.MentionCount);
        }
        finally
        {
            await alice1.DisposeAsync().ConfigureAwait(true);
            await alice2.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Reconnect_SyncRoomsAndSyncRoom_CatchUpMissedMessagesAndRejoinLiveGroup()
    {
        SocketSession alice = this.CreateClient();
        SocketSession bob1 = this.CreateClient();
        Guid bobDeviceId = Guid.NewGuid();
        Guid channelId;
        string bobToken;

        try
        {
            _ = await this.SignInAsync(alice, "sub-alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            bobToken = await this.SignInAsync(bob1, "sub-bob", "bob@chata.vn", "Bob", "chat-a", bobDeviceId).ConfigureAwait(true);

            OpenRoomOutcome channel = await alice
                .Rooms.CreateChannelAsync(RoomKind.PublicChannel, "thong-bao")
                .ConfigureAwait(true);
            Assert.True(channel.IsOk);
            channelId = channel.RoomId;

            Assert.Equal(OpStatus.Ok, await bob1.Rooms.JoinPublicChannelAsync(channelId).ConfigureAwait(true));
        }
        finally
        {
            await bob1.DisposeAsync().ConfigureAwait(true);
        }

        // Bob is offline while Alice sends 3 messages.
        try
        {
            for (int i = 1; i <= 3; i++)
            {
                SendMessageOutcome sent = await alice
                    .Messages.SendMessageAsync(channelId, Guid.CreateVersion7(), $"Offline msg {i}")
                    .ConfigureAwait(true);
                Assert.True(sent.IsOk);
                Assert.Equal(i, sent.RoomSeq);
            }

            // Bob reconnects with session token rotation, syncs rooms & missed delta, then receives live msg 4.
            SocketSession bob2 = this.CreateClient();
            try
            {
                Assert.True((await bob2.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
                SessionAuthOutcome auth = await bob2.DeviceSessions.AuthenticateSessionAsync(bobToken, bobDeviceId).ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, auth.Status);

                SyncRoomsOutcome rooms = await bob2.Rooms.SyncRoomsAsync().ConfigureAwait(true);
                Assert.True(rooms.IsOk);
                ChatRoomSummarySnapshot summary = Assert.Single(rooms.Rooms);
                Assert.Equal(channelId, summary.RoomId);
                Assert.Equal(3L, summary.LastSeq);
                Assert.Equal(3, summary.UnreadCountCapped);

                SyncRoomOutcome delta = await bob2.Messages.SyncRoomAsync(channelId, sinceModSeq: 0, limit: 50).ConfigureAwait(true);
                Assert.True(delta.IsOk);
                Assert.False(delta.HasMore);
                Assert.Equal(3, delta.Messages.Count);
                Assert.Equal(1L, delta.Messages[0].RoomSeq);
                Assert.Equal(3L, delta.Messages[2].RoomSeq);

                TaskCompletionSource<ChatTimelinePush> liveMsg4Tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
                using IDisposable sub = bob2.Messages.SubscribeRoomTimeline(p =>
                {
                    if (p.Message.RoomSeq == 4)
                    {
                        _ = liveMsg4Tcs.TrySetResult(p);
                    }
                });

                SendMessageOutcome sent4 = await alice
                    .Messages.SendMessageAsync(channelId, Guid.CreateVersion7(), "Live msg 4")
                    .ConfigureAwait(true);
                Assert.True(sent4.IsOk);

                ChatTimelinePush livePush = await liveMsg4Tcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
                Assert.Equal("Live msg 4", livePush.Message.Body);
            }
            finally
            {
                await bob2.DisposeAsync().ConfigureAwait(true);
            }
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SearchRoomMessages_WithOutOfRangeFromOrTo_ReturnsInvalid_AndConnectionStaysUsable()
    {
        SocketSession alice = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "sub-alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            OpenRoomOutcome room = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "search-range").ConfigureAwait(true);
            Assert.True(room.IsOk);

            (OpStatus fromStatus, IReadOnlyList<ChatMessageSnapshot> fromMessages) = await alice
                .Messages.SearchRoomMessagesAsync(room.RoomId, "x", fromUnixMs: long.MaxValue).ConfigureAwait(true);
            (OpStatus toStatus, IReadOnlyList<ChatMessageSnapshot> toMessages) = await alice
                .Messages.SearchRoomMessagesAsync(room.RoomId, "x", toUnixMs: 253_402_300_799_999L + 1).ConfigureAwait(true);
            (OpStatus negativeStatus, _) = await alice
                .Messages.SearchRoomMessagesAsync(room.RoomId, "x", fromUnixMs: -1).ConfigureAwait(true);
            (OpStatus atMaxStatus, _) = await alice
                .Messages.SearchRoomMessagesAsync(room.RoomId, "x", fromUnixMs: 253_402_300_799_999L).ConfigureAwait(true);
            (OpStatus validStatus, _) = await alice.Messages.SearchRoomMessagesAsync(room.RoomId, "x").ConfigureAwait(true);

            Assert.Equal(OpStatus.Invalid, fromStatus);
            Assert.Empty(fromMessages);
            Assert.Equal(OpStatus.Invalid, toStatus);
            Assert.Empty(toMessages);
            Assert.Equal(OpStatus.Invalid, negativeStatus);
            Assert.Equal(OpStatus.Ok, atMaxStatus);
            Assert.Equal(OpStatus.Ok, validStatus);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SearchRoomMessages_AllRooms_OverWebSocket_ReturnsOnlyMemberRooms()
    {
        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "sub-alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "sub-bob", "bob@chata.vn", "Bob", "chat-a").ConfigureAwait(true);

            OpenRoomOutcome aliceRoom = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "all-search-a").ConfigureAwait(true);
            OpenRoomOutcome bobRoom = await bob.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "all-search-b").ConfigureAwait(true);
            Assert.True(aliceRoom.IsOk);
            Assert.True(bobRoom.IsOk);

            _ = await alice.Messages.SendMessageAsync(aliceRoom.RoomId, Guid.CreateVersion7(), "Báo cáo doanh thu quý").ConfigureAwait(true);
            _ = await bob.Messages.SendMessageAsync(bobRoom.RoomId, Guid.CreateVersion7(), "Báo cáo bí mật của Bob").ConfigureAwait(true);

            (OpStatus status, IReadOnlyList<ChatMessageSnapshot> hits) = await alice
                .Messages.SearchRoomMessagesAsync(Guid.Empty, "bao cao").ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            ChatMessageSnapshot hit = Assert.Single(hits);
            Assert.Equal(aliceRoom.RoomId, hit.RoomId);
            Assert.Equal("Báo cáo doanh thu quý", hit.Body);
        }
        finally
        {
            await bob.DisposeAsync().ConfigureAwait(true);
            await alice.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task UpsertRoomBoardItem_WithOutOfRangeDueAt_ReturnsInvalid_AndConnectionStaysUsable()
    {
        SocketSession alice = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "sub-alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            OpenRoomOutcome room = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "board-range").ConfigureAwait(true);
            Assert.True(room.IsOk);

            (OpStatus badStatus, RoomBoardItemSnapshot? badItem) = await alice
                .Rooms.UpsertRoomBoardItemAsync(Guid.Empty, room.RoomId, RoomBoardItemKind.Reminder, "t", "c", dueAtUnixMs: long.MaxValue)
                .ConfigureAwait(true);
            (OpStatus goodStatus, _) = await alice
                .Rooms.UpsertRoomBoardItemAsync(Guid.Empty, room.RoomId, RoomBoardItemKind.Note, "t", "c")
                .ConfigureAwait(true);
            (OpStatus listStatus, IReadOnlyList<RoomBoardItemSnapshot> items) = await alice.Rooms.ListRoomBoardItemsAsync(room.RoomId).ConfigureAwait(true);

            Assert.Equal(OpStatus.Invalid, badStatus);
            Assert.Null(badItem);
            Assert.Equal(OpStatus.Ok, goodStatus);
            Assert.Equal(OpStatus.Ok, listStatus);
            _ = Assert.Single(items);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetRoomPreference_WithOutOfRangeMutedUntil_ReturnsInvalid_AndConnectionStaysUsable()
    {
        SocketSession alice = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "sub-alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            OpenRoomOutcome room = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "mute-range").ConfigureAwait(true);
            Assert.True(room.IsOk);

            OpStatus bad = await alice.Rooms.SetRoomPreferenceAsync(room.RoomId, false, long.MaxValue, false).ConfigureAwait(true);
            OpStatus indefinite = await alice.Rooms.SetRoomPreferenceAsync(room.RoomId, false, -1, false).ConfigureAwait(true);

            Assert.Equal(OpStatus.Invalid, bad);
            Assert.Equal(OpStatus.Ok, indefinite);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetRoomNotifyLevel_MetadataUpdatedPushReachesTheCallersSecondSession()
    {
        SocketSession alice1 = this.CreateClient();
        SocketSession alice2 = this.CreateClient();
        SocketSession bob = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice1, "sub-alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(alice2, "sub-alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "sub-bob", "bob@chata.vn", "Bob", "chat-a").ConfigureAwait(true);

            TaskCompletionSource<ChatRoomListPush> alice2Tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            ConcurrentQueue<ChatRoomListPush> bobMetadata = new();
            using IDisposable subAlice2 = alice2.Rooms.SubscribeRoomListChanged(p =>
            {
                if (p.ChangeKind == RoomListChangeKind.MetadataUpdated)
                {
                    _ = alice2Tcs.TrySetResult(p);
                }
            });
            using IDisposable subBob = bob.Rooms.SubscribeRoomListChanged(p =>
            {
                if (p.ChangeKind == RoomListChangeKind.MetadataUpdated)
                {
                    bobMetadata.Enqueue(p);
                }
            });

            OpenRoomOutcome dm = await alice1.Rooms.OpenDirectRoomAsync(_bobId.Value).ConfigureAwait(true);
            Assert.True(dm.IsOk);

            Assert.Equal(OpStatus.Ok, await alice1.Rooms.SetRoomNotifyLevelAsync(dm.RoomId, NotifyLevel.None).ConfigureAwait(true));

            ChatRoomListPush push = await alice2Tcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal(dm.RoomId, push.RoomId);
            Assert.Equal(RoomListChangeKind.MetadataUpdated, push.ChangeKind);

            SyncRoomsOutcome rooms = await alice2.Rooms.SyncRoomsAsync().ConfigureAwait(true);
            Assert.True(rooms.IsOk);
            Assert.Equal(NotifyLevel.None, Assert.Single(rooms.Rooms, r => r.RoomId == dm.RoomId).NotifyLevel);

            // A request round trip on bob's connection is ordered after any push already sent to it.
            Assert.True((await bob.Rooms.SyncRoomsAsync().ConfigureAwait(true)).IsOk);
            Assert.Empty(bobMetadata);
        }
        finally
        {
            await alice1.DisposeAsync().ConfigureAwait(true);
            await alice2.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task PermissionsAndCrossOrganizationIsolation_AreEnforcedOverWebSocket()
    {
        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        SocketSession guest = this.CreateClient();
        SocketSession mallory = this.CreateClient();

        try
        {
            _ = await this.SignInAsync(alice, "sub-alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "sub-bob", "bob@chata.vn", "Bob", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(guest, "sub-guesta", "guest@chata.vn", "Guest A", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(mallory, "sub-mallory", "mallory@chatb.vn", "Mallory", "chat-b").ConfigureAwait(true);

            OpenRoomOutcome guestCreate = await guest
                .Rooms.CreateChannelAsync(RoomKind.PublicChannel, "guest-nope")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Forbidden, guestCreate.Status);

            OpenRoomOutcome publicChannel = await alice
                .Rooms.CreateChannelAsync(RoomKind.PublicChannel, "public-a")
                .ConfigureAwait(true);
            Assert.True(publicChannel.IsOk);

            OpenRoomOutcome privateChannel = await alice
                .Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "private-a")
                .ConfigureAwait(true);
            Assert.True(privateChannel.IsOk);

            // Non-member Bob in same organization gets NotFound for private channel.
            SendMessageOutcome bobPrivateSend = await bob
                .Messages.SendMessageAsync(privateChannel.RoomId, Guid.CreateVersion7(), "sneak")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.NotFound, bobPrivateSend.Status);

            // Cross-organization Mallory in Organization B gets NotFound for Organization A rooms and members.
            Assert.Equal(OpStatus.NotFound, (await mallory.Rooms.OpenDirectRoomAsync(_aliceId.Value).ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.NotFound, await mallory.Rooms.JoinPublicChannelAsync(publicChannel.RoomId).ConfigureAwait(true));
            Assert.Equal(OpStatus.NotFound, (await mallory.Messages.SyncRoomAsync(publicChannel.RoomId, 0).ConfigureAwait(true)).Status);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
            await guest.DisposeAsync().ConfigureAwait(true);
            await mallory.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ConversationLabels_AndOrganizationDirectory_WorkOverWebSocket()
    {
        SocketSession aliceDevice1 = this.CreateClient();
        SocketSession aliceDevice2 = this.CreateClient();

        try
        {
            _ = await this.SignInAsync(aliceDevice1, "alice", "alice@chata.vn", "Alice", "chat-a", Guid.CreateVersion7()).ConfigureAwait(true);
            _ = await this.SignInAsync(aliceDevice2, "alice", "alice@chata.vn", "Alice", "chat-a", Guid.CreateVersion7()).ConfigureAwait(true);

            Nx.Socket.Identity.Members.MemberSearchSnapshot directory = await aliceDevice1
                .Members.SearchOrganizationMembersAsync(string.Empty, 50)
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, directory.Status);
            Assert.Contains(directory.Members, m => m.MemberId == _bobId.Value);
            Assert.DoesNotContain(directory.Members, m => m.MemberId == _malloryBId.Value);

            OpenRoomOutcome dmRoom = await aliceDevice1.Rooms.OpenDirectRoomAsync(_bobId.Value).ConfigureAwait(true);
            Assert.True(dmRoom.IsOk);

            TaskCompletionSource<IReadOnlyList<ConversationLabelSnapshot>> pushTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable sub = aliceDevice2.Labels.SubscribeConversationLabelsChanged(labels => pushTcs.TrySetResult(labels));

            UpsertConversationLabelOutcome created = await aliceDevice1
                .Labels.UpsertConversationLabelAsync(Guid.Empty, "Work", 3, 0, [dmRoom.RoomId])
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, created.Status);
            Assert.NotNull(created.Label);
            Assert.Equal("Work", created.Label.Name);
            Assert.Equal([dmRoom.RoomId], created.Label.RoomIds);

            IReadOnlyList<ConversationLabelSnapshot> pushed = await pushTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            ConversationLabelSnapshot pushedLabel = Assert.Single(pushed);
            Assert.Equal(created.Label.LabelId, pushedLabel.LabelId);

            SyncConversationLabelsOutcome synced = await aliceDevice2.Labels.SyncConversationLabelsAsync().ConfigureAwait(true);
            Assert.True(synced.IsOk);
            _ = Assert.Single(synced.Labels);

            Assert.Equal(OpStatus.Ok, await aliceDevice1.Labels.SetRoomConversationLabelsAsync(dmRoom.RoomId, []).ConfigureAwait(true));
            Assert.Equal(OpStatus.Ok, await aliceDevice1.Labels.DeleteConversationLabelAsync(created.Label.LabelId).ConfigureAwait(true));

            SyncConversationLabelsOutcome afterDelete = await aliceDevice1.Labels.SyncConversationLabelsAsync().ConfigureAwait(true);
            Assert.True(afterDelete.IsOk);
            Assert.Empty(afterDelete.Labels);
        }
        finally
        {
            await aliceDevice1.DisposeAsync().ConfigureAwait(true);
            await aliceDevice2.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ContactsAndStrangerPrivacy_OverEncryptedWebSocket_SyncsPushesAndEnforcesStrangerBlock()
    {
        await using SocketSession alice = this.CreateClient();
        await using SocketSession bob = this.CreateClient();

        _ = await this.SignInAsync(alice, "alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
        _ = await this.SignInAsync(bob, "bob", "bob@chata.vn", "Bob", "chat-a").ConfigureAwait(true);

        TaskCompletionSource bobPrivacyPushTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource bobRequestPushTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using IDisposable subBobContacts = bob.Contacts.SubscribeContactsChanged(() =>
        {
            // The push carries nothing: the first is Bob's own privacy change, the next Alice's request.
            if (!bobPrivacyPushTcs.TrySetResult())
            {
                _ = bobRequestPushTcs.TrySetResult();
            }
        });

        Assert.Equal(OpStatus.Ok, await bob.Contacts.SetStrangerMessagingPrivacyAsync(false).ConfigureAwait(true));
        await bobPrivacyPushTcs.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        OpenRoomOutcome dm = await alice.Rooms.OpenDirectRoomAsync(_bobId.Value).ConfigureAwait(true);
        Assert.True(dm.IsOk);

        SendMessageOutcome blocked = await alice
            .Messages.SendMessageAsync(dm.RoomId, Guid.CreateVersion7(), "Tin nhắn người lạ bị chặn")
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Forbidden, blocked.Status);

        SendFriendRequestOutcome sentReq = await alice
            .Contacts.SendFriendRequestAsync(_bobId.Value, "Xin chào Bob", "chat")
            .ConfigureAwait(true);
        Assert.True(sentReq.IsOk);

        await bobRequestPushTcs.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

        SyncContactsOutcome bobContacts = await bob.Contacts.SyncContactsAsync().ConfigureAwait(true);
        Assert.True(bobContacts.IsOk);
        FriendRequestSnapshot incoming = Assert.Single(bobContacts.IncomingRequests);
        Assert.Equal("Xin chào Bob", incoming.Greeting);
        Assert.Equal("chat", incoming.Source);

        Assert.Equal(OpStatus.Ok, await bob.Contacts.RespondFriendRequestAsync(incoming.RequestId, true).ConfigureAwait(true));

        SendMessageOutcome allowed = await alice
            .Messages.SendMessageAsync(dm.RoomId, Guid.CreateVersion7(), "Chào bạn Bob!")
            .ConfigureAwait(true);
        Assert.True(allowed.IsOk);
    }

    [Fact]
    public async Task SyncRoom_MoreChangesThanLimit_ReturnsNewestPageAndFlag()
    {
        await using SocketSession alice = this.CreateClient();
        _ = await this.SignInAsync(alice, "sub-alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);

        // A direct room avoids the per-endpoint CreateChannel rate limit shared by every test in this class.
        OpenRoomOutcome channel = await alice.Rooms.OpenDirectRoomAsync(_bobId.Value).ConfigureAwait(true);
        Assert.True(channel.IsOk);

        for (int i = 1; i <= 3; i++)
        {
            SendMessageOutcome sent = await alice
                .Messages.SendMessageAsync(channel.RoomId, Guid.CreateVersion7(), $"Msg {i}")
                .ConfigureAwait(true);
            Assert.True(sent.IsOk);
        }

        SyncRoomOutcome limited = await alice.Messages.SyncRoomAsync(channel.RoomId, sinceModSeq: 0, limit: 2).ConfigureAwait(true);
        Assert.True(limited.IsOk);
        Assert.True(limited.HasMore);
        Assert.Equal(2, limited.Messages.Count);
        Assert.Equal(2L, limited.Messages[0].RoomSeq);
        Assert.Equal(3L, limited.Messages[1].RoomSeq);

        SyncRoomOutcome full = await alice.Messages.SyncRoomAsync(channel.RoomId, sinceModSeq: 0, limit: 50).ConfigureAwait(true);
        Assert.True(full.IsOk);
        Assert.False(full.HasMore);
        Assert.Equal(3, full.Messages.Count);
    }

    [Fact]
    public async Task ChatMessage_FromSyncRoom_CarriesTheSendersMemberId()
    {
        await using SocketSession alice = this.CreateClient();
        _ = await this.SignInAsync(alice, "sub-alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);

        OpenRoomOutcome channel = await alice.Rooms.OpenDirectRoomAsync(_bobId.Value).ConfigureAwait(true);
        Assert.True(channel.IsOk);
        Assert.True((await alice.Messages.SendMessageAsync(channel.RoomId, Guid.CreateVersion7(), "hello").ConfigureAwait(true)).IsOk);

        SyncRoomOutcome synced = await alice.Messages.SyncRoomAsync(channel.RoomId, sinceModSeq: 0, limit: 50).ConfigureAwait(true);
        Assert.True(synced.IsOk);
        ChatMessageSnapshot message = Assert.Single(synced.Messages);
        Assert.Equal(_aliceId.Value, message.SenderId);
    }

    [Fact]
    public async Task RoomBoardItem_FromList_CarriesTheAuthorsMemberId()
    {
        await using SocketSession alice = this.CreateClient();
        _ = await this.SignInAsync(alice, "sub-alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);

        OpenRoomOutcome room = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "board-author").ConfigureAwait(true);
        Assert.True(room.IsOk);
        (OpStatus upsertStatus, _) = await alice
            .Rooms.UpsertRoomBoardItemAsync(Guid.Empty, room.RoomId, RoomBoardItemKind.Note, "t", "c")
            .ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, upsertStatus);

        (OpStatus listStatus, IReadOnlyList<RoomBoardItemSnapshot> items) = await alice.Rooms.ListRoomBoardItemsAsync(room.RoomId).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, listStatus);
        RoomBoardItemSnapshot item = Assert.Single(items);
        Assert.Equal(_aliceId.Value, item.AuthorId);
    }

    [Fact]
    public async Task ListMutualGroups_ReturnsOnlySharedNonDirectRooms()
    {
        await using SocketSession alice = this.CreateClient();
        _ = await this.SignInAsync(alice, "sub-alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);

        OpenRoomOutcome roomA = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "mutual-a").ConfigureAwait(true);
        OpenRoomOutcome roomB = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "mutual-b").ConfigureAwait(true);
        Assert.True(roomA.IsOk);
        Assert.True(roomB.IsOk);
        Assert.Equal(OpStatus.Ok, await alice.Rooms.AddRoomMembersAsync(roomA.RoomId, [_bobId.Value]).ConfigureAwait(true));
        OpenRoomOutcome dm = await alice.Rooms.OpenDirectRoomAsync(_bobId.Value).ConfigureAwait(true);
        Assert.True(dm.IsOk);

        (OpStatus status, IReadOnlyList<MutualGroupSnapshot> groups) = await alice.Rooms.ListMutualGroupsAsync(_bobId.Value).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, status);
        MutualGroupSnapshot group = Assert.Single(groups);
        Assert.Equal(roomA.RoomId, group.RoomId);
        Assert.Equal("mutual-a", group.Name);
        Assert.Equal(2, group.MemberCount);
        Assert.Equal(RoomKind.PrivateChannel, group.Kind);
        Assert.Equal(Guid.Empty, group.AvatarObjectId);
    }

    [Fact]
    public async Task PublicChannels_AreListedAndJoined_AndAreNotSeenByAnotherOrganization()
    {
        await using SocketSession alice = this.CreateClient();
        await using SocketSession bob = this.CreateClient();
        await using SocketSession mallory = this.CreateClient();
        _ = await this.SignInAsync(alice, "alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
        _ = await this.SignInAsync(bob, "bob", "bob@chata.vn", "Bob", "chat-a").ConfigureAwait(true);
        _ = await this.SignInAsync(mallory, "mallory", "mallory@chatb.vn", "Mallory", "chat-b").ConfigureAwait(true);
        OpenRoomOutcome open = await alice.Rooms.CreateChannelAsync(RoomKind.PublicChannel, "Đào tạo", "lich hoc").ConfigureAwait(true);
        OpenRoomOutcome hidden = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "Đào tạo kín").ConfigureAwait(true);
        Assert.True(open.IsOk);
        Assert.True(hidden.IsOk);

        PublicChannelsOutcome before = await bob.Rooms.ListPublicChannelsAsync("dao tao", Guid.Empty).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, before.Status);
        Assert.False(before.HasMore);
        Assert.Equal(new PublicChannelSnapshot(open.RoomId, "Đào tạo", "lich hoc", 1, false), Assert.Single(before.Channels));

        Assert.Equal(OpStatus.Ok, await bob.Rooms.JoinPublicChannelAsync(open.RoomId).ConfigureAwait(true));
        PublicChannelsOutcome after = await bob.Rooms.ListPublicChannelsAsync("dao tao", Guid.Empty).ConfigureAwait(true);
        Assert.Equal(new PublicChannelSnapshot(open.RoomId, "Đào tạo", "lich hoc", 2, true), Assert.Single(after.Channels));

        PublicChannelsOutcome foreign = await mallory.Rooms.ListPublicChannelsAsync(string.Empty, Guid.Empty).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, foreign.Status);
        Assert.Empty(foreign.Channels);
    }

    [Fact]
    public async Task SendFriendRequest_ProfileSource_RoundTripsToTheRecipient()
    {
        string? source = await this.SendRequestWithSourceAsync("profile").ConfigureAwait(true);
        Assert.Equal("profile", source);
    }

    [Fact]
    public async Task SendFriendRequest_UnknownSourceLabel_IsStoredAsEmpty()
    {
        string? source = await this.SendRequestWithSourceAsync("src").ConfigureAwait(true);
        Assert.Equal(string.Empty, source);
    }

    private async Task<string?> SendRequestWithSourceAsync(string label)
    {
        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "bob", "bob@chata.vn", "Bob", "chat-a").ConfigureAwait(true);

            SendFriendRequestOutcome sent = await alice.Contacts.SendFriendRequestAsync(_bobId.Value, "hi", label).ConfigureAwait(true);
            Assert.True(sent.IsOk);
            SyncContactsOutcome contacts = await bob.Contacts.SyncContactsAsync().ConfigureAwait(true);
            Assert.True(contacts.IsOk);
            return Assert.Single(contacts.IncomingRequests).Source;
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
        }
    }

    // Each write that changes who is in a room, or a role in it, sends the room one event; the connection that wrote,
    // somebody who left, another room and another organization get none.
    [Fact]
    public async Task RoomMembersChanged_GoesToTheRoomOnce_PerWriteThatChangedSomething()
    {
        MemberId carolId = MemberId.NewVersion7();
        MemberId daveId = MemberId.NewVersion7();
        await this.SeedMemberAsync(_organizationA, carolId, "carol@chata.vn", "Carol", OrganizationRole.Member, _time.GetUtcNow()).ConfigureAwait(true);
        await this.SeedMemberAsync(_organizationA, daveId, "dave@chata.vn", "Dave", OrganizationRole.Member, _time.GetUtcNow()).ConfigureAwait(true);

        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        SocketSession carol = this.CreateClient();
        SocketSession carolPhone = this.CreateClient();
        SocketSession dave = this.CreateClient();
        SocketSession mallory = this.CreateClient();
        SocketSession[] all = [alice, bob, carol, carolPhone, dave, mallory];
        string[] names = ["alice", "bob", "carol", "carolPhone", "dave", "mallory"];
        List<ConcurrentQueue<Guid>> received = [];
        List<IDisposable> subscriptions = [];
        try
        {
            _ = await this.SignInAsync(alice, "alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "bob", "bob@chata.vn", "Bob", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(carol, "carol", "carol@chata.vn", "Carol", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(carolPhone, "carol", "carol@chata.vn", "Carol", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(dave, "dave", "dave@chata.vn", "Dave", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(mallory, "mallory", "mallory@chatb.vn", "Mallory", "chat-b").ConfigureAwait(true);

            OpenRoomOutcome room = await alice.Rooms
                .CreateChannelAsync(RoomKind.PublicChannel, "members-changed", initialMemberIds: [_bobId.Value])
                .ConfigureAwait(true);
            Assert.True(room.IsOk);
            Assert.True((await dave.Rooms.CreateChannelAsync(RoomKind.PublicChannel, "another-room").ConfigureAwait(true)).IsOk);
            Assert.True((await mallory.Rooms.CreateChannelAsync(RoomKind.PublicChannel, "foreign-room").ConfigureAwait(true)).IsOk);

            foreach (SocketSession session in all)
            {
                ConcurrentQueue<Guid> queue = new();
                received.Add(queue);
                subscriptions.Add(session.Rooms.SubscribeRoomMembersChanged(queue.Enqueue));
            }

            async Task ExpectAsync(string step, params string[] receivers)
            {
                for (int i = 0; i < all.Length; i++)
                {
                    await SocketFence.PassAsync(all[i]).ConfigureAwait(false);
                    Guid[] expected = receivers.Contains(names[i]) ? [room.RoomId] : [];
                    Guid[] got = [.. received[i]];
                    Assert.True(expected.SequenceEqual(got), $"{step}: {names[i]} got {got.Length} event(s), expected {expected.Length}.");
                    received[i].Clear();
                }
            }

            Assert.Equal(OpStatus.Ok, await carol.Rooms.JoinPublicChannelAsync(room.RoomId).ConfigureAwait(true));
            await ExpectAsync("join", "alice", "bob", "carolPhone").ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, await carol.Rooms.JoinPublicChannelAsync(room.RoomId).ConfigureAwait(true));
            await ExpectAsync("join again").ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, await carol.Rooms.LeaveRoomAsync(room.RoomId).ConfigureAwait(true));
            await ExpectAsync("leave", "alice", "bob").ConfigureAwait(true);

            _ = await carol.Rooms.LeaveRoomAsync(room.RoomId).ConfigureAwait(true);
            await ExpectAsync("leave again").ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, await alice.Rooms.AddRoomMembersAsync(room.RoomId, [carolId.Value, daveId.Value]).ConfigureAwait(true));
            await ExpectAsync("add two", "bob", "carol", "carolPhone", "dave").ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, await alice.Rooms.AddRoomMembersAsync(room.RoomId, [carolId.Value]).ConfigureAwait(true));
            await ExpectAsync("add again").ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, await alice.Rooms.SetRoomMemberRoleAsync(room.RoomId, carolId.Value, RoomMemberRole.Moderator).ConfigureAwait(true));
            await ExpectAsync("promote", "bob", "carol", "carolPhone", "dave").ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, await alice.Rooms.SetRoomMemberRoleAsync(room.RoomId, carolId.Value, RoomMemberRole.Moderator).ConfigureAwait(true));
            await ExpectAsync("same role").ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, await alice.Rooms.RemoveRoomMemberAsync(room.RoomId, daveId.Value).ConfigureAwait(true));
            await ExpectAsync("remove", "bob", "carol", "carolPhone").ConfigureAwait(true);

            Assert.Equal(OpStatus.NotFound, await alice.Rooms.RemoveRoomMemberAsync(room.RoomId, daveId.Value).ConfigureAwait(true));
            await ExpectAsync("remove again").ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, await alice.Contacts.SendRoomInvitationAsync(room.RoomId, daveId.Value).ConfigureAwait(true));
            await ExpectAsync("invite").ConfigureAwait(true);

            SyncContactsOutcome contacts = await dave.Contacts.SyncContactsAsync().ConfigureAwait(true);
            Guid invitationId = Assert.Single(contacts.RoomInvitations).InvitationId;
            Assert.Equal(OpStatus.Ok, await dave.Contacts.RespondRoomInvitationAsync(invitationId, accept: true).ConfigureAwait(true));
            await ExpectAsync("accept", "alice", "bob", "carol", "carolPhone").ConfigureAwait(true);
        }
        finally
        {
            foreach (IDisposable subscription in subscriptions)
            {
                subscription.Dispose();
            }

            foreach (SocketSession session in all)
            {
                await session.DisposeAsync().ConfigureAwait(true);
            }
        }
    }

    private async Task<string> SignInAsync(
        SocketSession session,
        string subject,
        string email,
        string displayName,
        string organizationSlug,
        Guid? deviceId = null)
    {
        _ = subject;
        _ = displayName;
        WireHelloOutcome hello = await session.ConnectAndNegotiateAsync().ConfigureAwait(false);
        Assert.True(hello.IsOk);

        SignInWithPasswordOutcome complete = await session.DeviceSessions.SignInWithPasswordAsync(
            organizationSlug,
            email,
            "Test-Password-123!",
            deviceId ?? Guid.NewGuid(),
            "TestDevice").ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, complete.Status);
        return complete.SessionToken;
    }

    private SocketSession CreateClient()
        => new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "test-chat",
        });

    private async Task SeedMemberAsync(
        OrganizationId organizationId,
        MemberId memberId,
        string email,
        string displayName,
        OrganizationRole role,
        DateTimeOffset now)
    {
        string roleSlug = role switch
        {
            OrganizationRole.Owner => SystemRoleCatalog.OwnerSlug,
            OrganizationRole.Admin => SystemRoleCatalog.AdminSlug,
            OrganizationRole.Member => SystemRoleCatalog.MemberSlug,
            OrganizationRole.Guest => SystemRoleCatalog.GuestSlug,
            _ => SystemRoleCatalog.GuestSlug,
        };
        IReadOnlyList<OrganizationRoleDefinition> roles = await _identityStore.ListOrganizationRolesAsync(organizationId).ConfigureAwait(false);
        RoleId roleId = default;
        for (int i = 0; i < roles.Count; i++)
        {
            if (string.Equals(roles[i].Slug, roleSlug, StringComparison.Ordinal))
            {
                roleId = roles[i].Id;
                break;
            }
        }

        string passwordHash = Pbkdf2.Encoded.Hash("Test-Password-123!");
        await _identityStore.CreateProvisionedMemberAsync(
            organizationId,
            new MemberRecord
            {
                OrganizationId = organizationId,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = email,
                Role = role,
                Status = MemberStatus.Active,
                PasswordHash = passwordHash,
                CreatedAt = now,
            },
            [new MemberRoleAssignment(roleId, null)],
            new AuditLogEntry
            {
                OrganizationId = organizationId,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = now,
            }).ConfigureAwait(false);
    }
}
