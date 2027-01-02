// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nalix.Codec.Security.Hashing;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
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
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Oversee;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection;
using Nx.Socket.Identity.Sessions;
using Xunit;

namespace Nx.Host.Tests.Chat;

[Collection("NxHostWebSocket")]
public sealed class ChatPresenceWebSocketIntegrationTests : IAsyncLifetime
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
    private MemberId _auditorId;
    private MemberId _carolId;
    private MemberId _ownerId;

    public ChatPresenceWebSocketIntegrationTests() => _chatStore = new InMemoryChatStore(_time, _identityStore);

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-chat-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);


        _organizationA = OrganizationId.NewVersion7();
        _organizationB = OrganizationId.NewVersion7();
        _aliceId = MemberId.NewVersion7();
        _bobId = MemberId.NewVersion7();
        _auditorId = MemberId.NewVersion7();
        _carolId = MemberId.NewVersion7();
        _ownerId = MemberId.NewVersion7();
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

        await this.SeedMemberAsync(_organizationA, _aliceId, "alice@chata.vn", "Alice", OrganizationRole.Member, SystemRoleCatalog.MemberSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, _bobId, "bob@chata.vn", "Bob", OrganizationRole.Member, SystemRoleCatalog.MemberSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, _auditorId, "auditor@chata.vn", "Auditor", OrganizationRole.Member, SystemRoleCatalog.AuditorSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationB, _carolId, "carol@chatb.vn", "Carol", OrganizationRole.Member, SystemRoleCatalog.MemberSlug, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, _ownerId, "owner@chata.vn", "Owner", OrganizationRole.Owner, SystemRoleCatalog.OwnerSlug, now).ConfigureAwait(false);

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
                            Search = _chatStore,
                            Board = _chatStore,
                            DirectMessagePolicy = _chatStore,
                            SendPrecheck = new InMemorySendPrecheckStore(_chatStore, _chatStore, _identityStore),
                            Friendships = _chatStore,
                            Invitations = _chatStore,
                            Oversee = _chatStore,
                            Mutations = _chatStore,
                            Reactions = _chatStore,
                            Administration = _chatStore,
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
    public async Task TypingEvent_IsDeliveredToOtherMemberOnly()
    {
        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "bob", "bob@chata.vn", "Bob", "chat-a").ConfigureAwait(true);
            ConcurrentQueue<RoomTypingPush> bobTyping = new();
            ConcurrentQueue<RoomTypingPush> aliceTyping = new();
            using IDisposable bobSub = bob.Messages.SubscribeRoomTyping(bobTyping.Enqueue);
            using IDisposable aliceSub = alice.Messages.SubscribeRoomTyping(aliceTyping.Enqueue);
            OpenRoomOutcome room = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "typing", "t", RoomPostPolicy.AllMembers, [_bobId.Value]).ConfigureAwait(true);
            Assert.True(room.IsOk);

            Assert.Equal(OpStatus.Ok, await alice.Messages.SetTypingAsync(room.RoomId, true).ConfigureAwait(true));
            await SocketFence.PassAsync(bob).ConfigureAwait(true);
            await SocketFence.PassAsync(alice).ConfigureAwait(true);

            RoomTypingPush push = Assert.Single(bobTyping);
            Assert.Equal(room.RoomId, push.RoomId);
            Assert.Equal(_aliceId.Value, push.MemberId);
            Assert.True(push.IsTyping);
            Assert.Empty(aliceTyping);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task TypingEvent_IsNotDeliveredToMemberOfAnotherOrganization()
    {
        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        SocketSession carol = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "bob", "bob@chata.vn", "Bob", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(carol, "carol", "carol@chatb.vn", "Carol", "chat-b").ConfigureAwait(true);
            ConcurrentQueue<RoomTypingPush> bobTyping = new();
            ConcurrentQueue<RoomTypingPush> carolTyping = new();
            using IDisposable bobSub = bob.Messages.SubscribeRoomTyping(bobTyping.Enqueue);
            using IDisposable carolSub = carol.Messages.SubscribeRoomTyping(carolTyping.Enqueue);
            OpenRoomOutcome room = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "typing", "t", RoomPostPolicy.AllMembers, [_bobId.Value]).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, await alice.Messages.SetTypingAsync(room.RoomId, true).ConfigureAwait(true));
            Assert.NotEqual(OpStatus.Ok, await carol.Messages.SetTypingAsync(room.RoomId, true).ConfigureAwait(true));
            await SocketFence.PassAsync(bob).ConfigureAwait(true);
            await SocketFence.PassAsync(carol).ConfigureAwait(true);

            _ = Assert.Single(bobTyping);
            Assert.Empty(carolTyping);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
            await carol.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task TypingEvent_IsNotDeliveredToNonMemberOfSameOrganization()
    {
        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        SocketSession owner = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "bob", "bob@chata.vn", "Bob", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(owner, "owner", "owner@chata.vn", "Owner", "chat-a").ConfigureAwait(true);
            ConcurrentQueue<RoomTypingPush> ownerTyping = new();
            using IDisposable ownerSub = owner.Messages.SubscribeRoomTyping(ownerTyping.Enqueue);
            OpenRoomOutcome room = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "typing", "t", RoomPostPolicy.AllMembers, [_bobId.Value]).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, await alice.Messages.SetTypingAsync(room.RoomId, true).ConfigureAwait(true));
            Assert.Equal(OpStatus.NotFound, await owner.Messages.SetTypingAsync(room.RoomId, true).ConfigureAwait(true));
            await SocketFence.PassAsync(owner).ConfigureAwait(true);

            Assert.Empty(ownerTyping);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
            await owner.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SetTyping_BurstOverRateLimit_IsRejectedByNalixRateLimiter()
    {
        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "bob", "bob@chata.vn", "Bob", "chat-a").ConfigureAwait(true);
            ConcurrentQueue<RoomTypingPush> bobTyping = new();
            using IDisposable bobSub = bob.Messages.SubscribeRoomTyping(bobTyping.Enqueue);
            OpenRoomOutcome room = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "typing", "t", RoomPostPolicy.AllMembers, [_bobId.Value]).ConfigureAwait(true);

            const int Burst = 40;
            OpStatus[] statuses = await Task.WhenAll(Enumerable.Range(0, Burst).Select(async _ =>
            {
                try
                {
                    return await alice.Messages.SetTypingAsync(room.RoomId, true).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    return RequestRejectionMapper.ToStatus(ex);
                }
            })).ConfigureAwait(true);
            await SocketFence.PassAsync(bob).ConfigureAwait(true);

            Assert.Contains(statuses, static s => s != OpStatus.Ok);
            Assert.True(statuses.Count(static s => s == OpStatus.Ok) < Burst);
            Assert.True(bobTyping.Count < Burst);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ReadReceipt_IsDeliveredToOtherMemberWithAdvancedSeq()
    {
        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "bob", "bob@chata.vn", "Bob", "chat-a").ConfigureAwait(true);
            ConcurrentQueue<RoomReadReceiptPush> aliceReceipts = new();
            using IDisposable aliceSub = alice.Messages.SubscribeRoomReadReceipts(aliceReceipts.Enqueue);
            OpenRoomOutcome room = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "receipts", "t", RoomPostPolicy.AllMembers, [_bobId.Value]).ConfigureAwait(true);
            SendMessageOutcome sent = await alice.Messages.SendMessageAsync(room.RoomId, Guid.CreateVersion7(), "hello").ConfigureAwait(true);
            Assert.True(sent.IsOk);

            Assert.Equal(OpStatus.Ok, await bob.Messages.MarkRoomReadAsync(room.RoomId, sent.RoomSeq).ConfigureAwait(true));
            await SocketFence.PassAsync(alice).ConfigureAwait(true);

            RoomReadReceiptPush push = Assert.Single(aliceReceipts);
            Assert.Equal(room.RoomId, push.RoomId);
            Assert.Equal(_bobId.Value, push.MemberId);
            Assert.Equal(sent.RoomSeq, push.LastReadSeq);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task GetRoomReadStates_AfterOtherMemberRead_ReportsTheirSeq()
    {
        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "bob", "bob@chata.vn", "Bob", "chat-a").ConfigureAwait(true);
            OpenRoomOutcome room = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "states", "t", RoomPostPolicy.AllMembers, [_bobId.Value]).ConfigureAwait(true);
            SendMessageOutcome sent = await alice.Messages.SendMessageAsync(room.RoomId, Guid.CreateVersion7(), "hello").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, await bob.Messages.MarkRoomReadAsync(room.RoomId, sent.RoomSeq).ConfigureAwait(true));

            RoomReadStatesOutcome states = await alice.Messages.GetRoomReadStatesAsync(room.RoomId).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, states.Status);
            Assert.True(states.ReceiptsEnabled);
            Assert.False(states.IsAggregate);
            Assert.Equal([_bobId.Value], states.MemberIds);
            Assert.Equal([sent.RoomSeq], states.ReadSeqs);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task OverseeRead_EmitsNoTypingOrReadReceipt()
    {
        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        SocketSession auditor = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "bob", "bob@chata.vn", "Bob", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(auditor, "auditor", "auditor@chata.vn", "Auditor", "chat-a").ConfigureAwait(true);
            ConcurrentQueue<RoomTypingPush> typing = new();
            ConcurrentQueue<RoomReadReceiptPush> receipts = new();
            using IDisposable t1 = alice.Messages.SubscribeRoomTyping(typing.Enqueue);
            using IDisposable t2 = bob.Messages.SubscribeRoomTyping(typing.Enqueue);
            using IDisposable r1 = alice.Messages.SubscribeRoomReadReceipts(receipts.Enqueue);
            using IDisposable r2 = bob.Messages.SubscribeRoomReadReceipts(receipts.Enqueue);
            OpenRoomOutcome room = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "oversee", "t", RoomPostPolicy.AllMembers, [_bobId.Value]).ConfigureAwait(true);
            _ = await alice.Messages.SendMessageAsync(room.RoomId, Guid.CreateVersion7(), "private body").ConfigureAwait(true);

            _ = await auditor.Oversee.ListOverseeRoomsAsync(Guid.Empty, 50).ConfigureAwait(true);
            OverseeHistoryOutcome history = await auditor.Oversee.ReadOverseeRoomHistoryAsync(room.RoomId, 0, 50).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, history.Status);
            Assert.NotEqual(OpStatus.Ok, await auditor.Messages.SetTypingAsync(room.RoomId, true).ConfigureAwait(true));
            await SocketFence.PassAsync(alice).ConfigureAwait(true);
            await SocketFence.PassAsync(bob).ConfigureAwait(true);

            Assert.Empty(typing);
            Assert.Empty(receipts);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
            await auditor.DisposeAsync().ConfigureAwait(true);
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
        string roleSlug,
        DateTimeOffset now)
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = await _identityStore.ListOrganizationRolesAsync(organizationId).ConfigureAwait(false);
        RoleId roleId = roles.First(r => string.Equals(r.Slug, roleSlug, StringComparison.Ordinal)).Id;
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
