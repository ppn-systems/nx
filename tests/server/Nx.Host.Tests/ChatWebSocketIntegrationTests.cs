// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Identifiers;
using Nx.Abstractions.Registry;
using Nx.Application.Chat;
using Nx.Application.Identity;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Host.Configuration;
using Nx.Infrastructure.Oidc;
using Nx.Infrastructure.Registry;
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
    private NxHostRuntime? _runtime;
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
            RegistryOrganizationId = "reg-chat-a",
            Slug = "chat-a",
            Name = "Chat Org A",
            Status = OrganizationStatus.Active,
            AllowedGoogleDomains = ["chata.vn"],
            CreatedAt = now,
        }).ConfigureAwait(false);

        await _identityStore.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _orgB,
            RegistryOrganizationId = "reg-chat-b",
            Slug = "chat-b",
            Name = "Chat Org B",
            Status = OrganizationStatus.Active,
            AllowedGoogleDomains = ["chatb.vn"],
            CreatedAt = now,
        }).ConfigureAwait(false);

        await this.SeedMemberAsync(_orgA, _aliceId, "alice@chata.vn", "Alice", OrganizationRole.Member, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_orgA, _bobId, "bob@chata.vn", "Bob", OrganizationRole.Member, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_orgA, _guestAId, "guest@chata.vn", "Guest A", OrganizationRole.Guest, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_orgB, _malloryBId, "mallory@chatb.vn", "Mallory", OrganizationRole.Owner, now).ConfigureAwait(false);

        InMemoryTenantRegistry registry = new("Development", _time);
        RegisterOrgAndAccounts(registry, "reg-chat-a", now, "sub-alice", "sub-bob", "sub-guesta");
        RegisterOrgAndAccounts(registry, "reg-chat-b", now, "sub-mallory");

        CachingTenantRegistryDecorator cachingRegistry = new(registry, _time);
        ConnectionNonceStore nonceStore = new(_time);
        SandboxOidcVerifier oidc = new("Development");
        UuidV7IdGenerator idGenerator = new();

        NxHostOptions options = new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            MaxConnections = 128,
            ServerId = "srv-chat-ws",
        };

        _runtime = Startup.BuildHost(
            options,
            NullLogger.Instance,
            realtime =>
            {
                IdentitySessionService service = new(
                    _identityStore,
                    oidc,
                    cachingRegistry,
                    nonceStore,
                    realtime,
                    idGenerator,
                    _time,
                    NullLogger<IdentitySessionService>.Instance,
                    "srv-chat-ws");
                return (service, nonceStore.ClearConnection);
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
        NxSocketSession alice1 = this.CreateClient();
        NxSocketSession alice2 = this.CreateClient();
        NxSocketSession bob = this.CreateClient();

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
                if (p.ChangeKind == RoomListChangeKindWire.Joined)
                {
                    _ = alice2JoinedTcs.TrySetResult(p);
                }
                else if (p.ChangeKind == RoomListChangeKindWire.ReadStateUpdated)
                {
                    _ = alice2ReadTcs.TrySetResult(p);
                }
            });
            using IDisposable subBobL = bob.SubscribeRoomListChanges(p =>
            {
                if (p.ChangeKind == RoomListChangeKindWire.Joined)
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
        NxSocketSession alice = this.CreateClient();
        NxSocketSession bob1 = this.CreateClient();
        Guid bobDeviceId = Guid.NewGuid();
        Guid channelId;
        string bobToken;

        try
        {
            _ = await this.SignInAsync(alice, "sub-alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            bobToken = await this.SignInAsync(bob1, "sub-bob", "bob@chata.vn", "Bob", "chat-a", bobDeviceId).ConfigureAwait(true);

            OpenRoomOutcome channel = await alice
                .CreateChannelAsync(RoomKindWire.PublicChannel, "thong-bao")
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
            NxSocketSession bob2 = this.CreateClient();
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
        NxSocketSession alice = this.CreateClient();
        NxSocketSession bob = this.CreateClient();
        NxSocketSession guest = this.CreateClient();
        NxSocketSession mallory = this.CreateClient();

        try
        {
            _ = await this.SignInAsync(alice, "sub-alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "sub-bob", "bob@chata.vn", "Bob", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(guest, "sub-guesta", "guest@chata.vn", "Guest A", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(mallory, "sub-mallory", "mallory@chatb.vn", "Mallory", "chat-b").ConfigureAwait(true);

            OpenRoomOutcome guestCreate = await guest
                .CreateChannelAsync(RoomKindWire.PublicChannel, "guest-nope")
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Forbidden, guestCreate.Status);

            OpenRoomOutcome publicChannel = await alice
                .CreateChannelAsync(RoomKindWire.PublicChannel, "public-a")
                .ConfigureAwait(true);
            Assert.True(publicChannel.IsOk);

            OpenRoomOutcome privateChannel = await alice
                .CreateChannelAsync(RoomKindWire.PrivateChannel, "private-a")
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
        NxSocketSession session,
        string subject,
        string email,
        string displayName,
        string orgSlug,
        Guid? deviceId = null)
    {
        WireHelloOutcome hello = await session.ConnectAndNegotiateAsync().ConfigureAwait(false);
        Assert.True(hello.IsOk);

        BeginSignInOutcome begin = await session.BeginOidcSignInAsync(OidcProvider.Google).ConfigureAwait(false);
        Assert.True(begin.IsOk);

        CompleteSignInOutcome complete = await session.CompleteOidcSignInAsync(
            OidcProvider.Google,
            $"sandbox|google|{subject}|{email}|{displayName}|{begin.Nonce}",
            string.Empty,
            string.Empty,
            string.Empty,
            deviceId ?? Guid.NewGuid(),
            "TestDevice",
            orgSlug).ConfigureAwait(false);
        Assert.True(complete.IsOk);
        return complete.SessionToken;
    }

    private NxSocketSession CreateClient()
        => new(new NxSocketOptions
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
        => await _identityStore.CreateInvitedMemberAsync(
            orgId,
            new MemberRecord
            {
                OrganizationId = orgId,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = email,
                Role = role,
                Status = MemberStatus.Invited,
                CreatedAt = now,
            },
            new AccountInviteRecord
            {
                OrganizationId = orgId,
                Id = InviteId.NewVersion7(),
                MemberId = memberId,
                EmailNormalized = email,
                TokenHash = SHA256.HashData(Encoding.UTF8.GetBytes(email)),
                ExpiresAt = now.AddDays(7),
                CreatedBy = memberId,
                CreatedAt = now,
            }).ConfigureAwait(false);

    private static void RegisterOrgAndAccounts(
        InMemoryTenantRegistry registry,
        string regOrgId,
        DateTimeOffset now,
        params string[] subjects)
    {
        registry.RegisterOrganization(new RegistryOrganization
        {
            RegistryOrganizationId = regOrgId,
            Status = RegistryOrganizationStatus.Registered,
            DisplayName = regOrgId,
            Mode = RegistryDeploymentMode.Saas,
            Entitlements = new RegistryEntitlements(100, true, 365),
            IssuedAt = now,
        });

        for (int i = 0; i < subjects.Length; i++)
        {
            registry.RegisterAccount(regOrgId, "google", subjects[i], new RegistryAccount
            {
                RegistryAccountId = subjects[i],
                Status = RegistryAccountStatus.Registered,
                IssuedAt = now,
            });
        }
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
