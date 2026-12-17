// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Application.Chat;
using Nx.Application.Identity;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Host.Configuration;
using Nx.Infrastructure.Identifiers;
using Nx.Infrastructure.Security;
using Nx.Socket.Chat;
using Nx.Socket.Identity;
using Nx.Socket.Session;
using Xunit;

namespace Nx.Host.Tests;

[Collection("NxHostWebSocket")]
public sealed class ChatWebSocketIntegrationTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly TestIdentityStore _identityStore = new();
    private readonly TestChatStore _chatStore = new();
    private string _tempDir = string.Empty;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57330/ws/");
    private string _serverPublicKeyHex = string.Empty;

    private OrganizationId _orgA;
    private OrganizationId _orgB;
    private MemberId _aliceId;
    private MemberId _bobId;
    private MemberId _guestAId;
    private MemberId _malloryBId;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-chat-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);

        ushort port = AllocateFreeTcpPort();
        _wsUri = new Uri($"ws://127.0.0.1:{port}/ws/");

        _orgA = OrganizationId.NewVersion7();
        _orgB = OrganizationId.NewVersion7();
        _aliceId = MemberId.NewVersion7();
        _bobId = MemberId.NewVersion7();
        _guestAId = MemberId.NewVersion7();
        _malloryBId = MemberId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();

        await _identityStore.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _orgA,
            Slug = "chat-a",
            Name = "Chat Org A",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);

        await _identityStore.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _orgB,
            Slug = "chat-b",
            Name = "Chat Org B",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);

        await _identityStore.EnsureSystemRolesSeededAsync(_orgA, SystemRoleCatalog.CreateSystemRoles(_orgA, now)).ConfigureAwait(false);
        await _identityStore.EnsureSystemRolesSeededAsync(_orgB, SystemRoleCatalog.CreateSystemRoles(_orgB, now)).ConfigureAwait(false);

        await this.SeedMemberAsync(_orgA, _aliceId, "alice@chata.vn", "Alice", OrganizationRole.Member, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_orgA, _bobId, "bob@chata.vn", "Bob", OrganizationRole.Member, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_orgA, _guestAId, "guest@chata.vn", "Guest A", OrganizationRole.Guest, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_orgB, _malloryBId, "mallory@chatb.vn", "Mallory", OrganizationRole.Owner, now).ConfigureAwait(false);

        ConnectionAuthThrottle authThrottle = new();
        SessionTokenCodec tokenCodec = new();
        UuidV7IdGenerator idGenerator = new();

        HostOptions options = new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            MaxConnections = 128,
        };

        _runtime = Startup.BuildHost(
            options,
            NullLogger.Instance,
            realtime =>
            {
                OrganizationRbacService rbac = new(_identityStore, realtime, idGenerator, _time);
                IdentitySessionService service = new(
                    _identityStore,
                    new Pbkdf2PasswordHasher(iterations: 1_000),
                    tokenCodec,
                    authThrottle,
                    rbac,
                    realtime,
                    idGenerator,
                    _time,
                    NullLogger<IdentitySessionService>.Instance);
                return (service, rbac, authThrottle.ClearConnection);
            },
            chatFactory: realtime => new ChatRoomService(
                _chatStore,
                _identityStore,
                realtime,
                idGenerator,
                _time,
                NullLogger<ChatRoomService>.Instance));

        await _runtime.Application.ActivateAsync(CancellationToken.None).ConfigureAwait(false);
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

            using IDisposable subA1T = alice1.SubscribeRoomTimeline(p =>
            {
                alice1Timeline.Enqueue(p);
                if (p.RoomSeq == 2)
                {
                    _ = alice1ReplyTcs.TrySetResult(p);
                }
            });
            using IDisposable subA2T = alice2.SubscribeRoomTimeline(p =>
            {
                alice2Timeline.Enqueue(p);
                if (p.RoomSeq == 1)
                {
                    _ = alice2Msg1Tcs.TrySetResult(p);
                }
            });
            using IDisposable subBobT = bob.SubscribeRoomTimeline(p =>
            {
                bobTimeline.Enqueue(p);
                if (p.RoomSeq == 1)
                {
                    _ = bobMsg1Tcs.TrySetResult(p);
                }
            });
            using IDisposable subA2L = alice2.SubscribeRoomListChanges(p =>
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
            using IDisposable subBobL = bob.SubscribeRoomListChanges(p =>
            {
                if (p.ChangeKind == RoomListChangeKind.Joined)
                {
                    _ = bobJoinedTcs.TrySetResult(p);
                }
            });

            OpenRoomOutcome dm = await alice1.OpenDirectRoomAsync(_bobId.Value).ConfigureAwait(true);
            Assert.True(dm.IsOk);
            Assert.True(dm.Created);

            ChatRoomListPush alice2JoinPush = await alice2JoinedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            ChatRoomListPush bobJoinPush = await bobJoinedTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal(dm.RoomId, alice2JoinPush.RoomId);
            Assert.Equal(dm.RoomId, bobJoinPush.RoomId);

            Guid clientMsg1 = Guid.CreateVersion7();
            SendMessageOutcome sent1 = await alice1.SendMessageAsync(dm.RoomId, clientMsg1, "Xin chào Bob").ConfigureAwait(true);
            Assert.True(sent1.IsOk);
            Assert.Equal(1L, sent1.RoomSeq);

            ChatTimelinePush bobReceived = await bobMsg1Tcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            ChatTimelinePush alice2Received = await alice2Msg1Tcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal("Xin chào Bob", bobReceived.Message.Body);
            Assert.Equal(sent1.MessageId, alice2Received.Message.MessageId);

            // Idempotent retry on alice1 returns same ack and does NOT push a duplicate to bob or alice1.
            SendMessageOutcome retry1 = await alice1.SendMessageAsync(dm.RoomId, clientMsg1, "Xin chào Bob").ConfigureAwait(true);
            Assert.True(retry1.IsOk);
            Assert.Equal(sent1.MessageId, retry1.MessageId);
            Assert.Equal(1L, retry1.RoomSeq);

            // Bob sends inline quote-reply to Alice's message 1, mentioning Alice.
            SendMessageOutcome sent2 = await bob.SendMessageAsync(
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
            Assert.DoesNotContain(alice1Timeline, p => p.RoomSeq == 1);
            _ = Assert.Single(bobTimeline);

            // Alice marks read up to seq 2 on device 1 -> device 2 receives ReadStateUpdated on m:.
            OpStatus readStatus = await alice1.MarkRoomReadAsync(dm.RoomId, 2L).ConfigureAwait(true);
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
                .CreateChannelAsync(RoomKind.PublicChannel, "thong-bao")
                .ConfigureAwait(true);
            Assert.True(channel.IsOk);
            channelId = channel.RoomId;

            Assert.Equal(OpStatus.Ok, await bob1.JoinPublicChannelAsync(channelId).ConfigureAwait(true));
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
                    .SendMessageAsync(channelId, Guid.CreateVersion7(), $"Offline msg {i}")
                    .ConfigureAwait(true);
                Assert.True(sent.IsOk);
                Assert.Equal(i, sent.RoomSeq);
            }

            // Bob reconnects with session token rotation, syncs rooms & missed delta, then receives live msg 4.
            SocketSession bob2 = this.CreateClient();
            try
            {
                Assert.True((await bob2.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
                SessionAuthOutcome auth = await bob2.AuthenticateSessionAsync(bobToken, bobDeviceId).ConfigureAwait(true);
                Assert.True(auth.IsOk);

                SyncRoomsOutcome rooms = await bob2.SyncRoomsAsync().ConfigureAwait(true);
                Assert.True(rooms.IsOk);
                ChatRoomSummarySnapshot summary = Assert.Single(rooms.Rooms);
                Assert.Equal(channelId, summary.RoomId);
                Assert.Equal(3L, summary.LastSeq);
                Assert.Equal(3, summary.UnreadCountCapped);

                SyncRoomOutcome delta = await bob2.SyncRoomAsync(channelId, sinceModSeq: 0, limit: 50).ConfigureAwait(true);
                Assert.True(delta.IsOk);
                Assert.False(delta.Limited);
                Assert.Equal(3L, delta.HeadSeq);
                Assert.Equal(3, delta.Messages.Count);
                Assert.Equal(1L, delta.Messages[0].RoomSeq);
                Assert.Equal(3L, delta.Messages[2].RoomSeq);

                TaskCompletionSource<ChatTimelinePush> liveMsg4Tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
                using IDisposable sub = bob2.SubscribeRoomTimeline(p =>
                {
                    if (p.RoomSeq == 4)
                    {
                        _ = liveMsg4Tcs.TrySetResult(p);
                    }
                });

                SendMessageOutcome sent4 = await alice
                    .SendMessageAsync(channelId, Guid.CreateVersion7(), "Live msg 4")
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
                .CreateChannelAsync(RoomKind.PublicChannel, "guest-nope")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Forbidden, guestCreate.Status);

            OpenRoomOutcome publicChannel = await alice
                .CreateChannelAsync(RoomKind.PublicChannel, "public-a")
                .ConfigureAwait(true);
            Assert.True(publicChannel.IsOk);

            OpenRoomOutcome privateChannel = await alice
                .CreateChannelAsync(RoomKind.PrivateChannel, "private-a")
                .ConfigureAwait(true);
            Assert.True(privateChannel.IsOk);

            // Non-member Bob in same org gets NotFound for private channel.
            SendMessageOutcome bobPrivateSend = await bob
                .SendMessageAsync(privateChannel.RoomId, Guid.CreateVersion7(), "sneak")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.NotFound, bobPrivateSend.Status);

            // Cross-org Mallory in Org B gets NotFound for Org A rooms and members.
            Assert.Equal(OpStatus.NotFound, (await mallory.OpenDirectRoomAsync(_aliceId.Value).ConfigureAwait(true)).Status);
            Assert.Equal(OpStatus.NotFound, await mallory.JoinPublicChannelAsync(publicChannel.RoomId).ConfigureAwait(true));
            Assert.Equal(OpStatus.NotFound, (await mallory.SyncRoomAsync(publicChannel.RoomId, 0).ConfigureAwait(true)).Status);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
            await guest.DisposeAsync().ConfigureAwait(true);
            await mallory.DisposeAsync().ConfigureAwait(true);
        }
    }

    private async Task<string> SignInAsync(
        SocketSession session,
        string subject,
        string email,
        string displayName,
        string orgSlug,
        Guid? deviceId = null)
    {
        _ = subject;
        _ = displayName;
        WireHelloOutcome hello = await session.ConnectAndNegotiateAsync().ConfigureAwait(false);
        Assert.True(hello.IsOk);

        SignInWithPasswordOutcome complete = await session.SignInWithPasswordAsync(
            orgSlug,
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
        OrganizationId orgId,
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
        IReadOnlyList<OrganizationRoleDefinition> roles = await _identityStore.ListOrganizationRolesAsync(orgId).ConfigureAwait(false);
        RoleId roleId = default;
        for (int i = 0; i < roles.Count; i++)
        {
            if (string.Equals(roles[i].Slug, roleSlug, StringComparison.Ordinal))
            {
                roleId = roles[i].Id;
                break;
            }
        }

        string passwordHash = new Pbkdf2PasswordHasher(iterations: 1_000).HashPassword("Test-Password-123!");
        await _identityStore.CreateProvisionedMemberAsync(
            orgId,
            new MemberRecord
            {
                OrganizationId = orgId,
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
                OrganizationId = orgId,
                Id = Guid.CreateVersion7(),
                ActorMemberId = memberId,
                TargetMemberId = memberId,
                Action = AuditActionKind.MemberProvisioned,
                CreatedAt = now,
            }).ConfigureAwait(false);
    }

    private static ushort AllocateFreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        ushort port = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
