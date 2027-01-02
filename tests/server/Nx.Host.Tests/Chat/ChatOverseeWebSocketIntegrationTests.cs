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
using Nx.Domain.Chat;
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
public sealed class ChatOverseeWebSocketIntegrationTests : IAsyncLifetime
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
    private MemberId _ownerId;

    public ChatOverseeWebSocketIntegrationTests() => _chatStore = new InMemoryChatStore(_time, _identityStore);

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-chat-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);


        _organizationA = OrganizationId.NewVersion7();
        _organizationB = OrganizationId.NewVersion7();
        _aliceId = MemberId.NewVersion7();
        _bobId = MemberId.NewVersion7();
        _auditorId = MemberId.NewVersion7();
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
    public async Task Auditor_ListsAndReadsNonMemberChannel_WithOneAuditRowPerCall_AndNoSideEffectsForMembers()
    {
        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        SocketSession auditor = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "bob", "bob@chata.vn", "Bob", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(auditor, "auditor", "auditor@chata.vn", "Auditor", "chat-a").ConfigureAwait(true);

            ConcurrentQueue<ChatTimelinePush> bobTimeline = new();
            ConcurrentQueue<ChatRoomListPush> bobRoomList = new();
            ConcurrentQueue<ChatTimelinePush> auditorTimeline = new();
            ConcurrentQueue<ChatRoomListPush> auditorRoomList = new();
            using IDisposable bobT = bob.Messages.SubscribeRoomTimeline(bobTimeline.Enqueue);
            using IDisposable bobL = bob.Rooms.SubscribeRoomListChanged(bobRoomList.Enqueue);
            using IDisposable audT = auditor.Messages.SubscribeRoomTimeline(auditorTimeline.Enqueue);
            using IDisposable audL = auditor.Rooms.SubscribeRoomListChanged(auditorRoomList.Enqueue);

            OpenRoomOutcome room = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "secret-ops", "topic", RoomPostPolicy.AllMembers, [_bobId.Value]).ConfigureAwait(true);
            Assert.True(room.IsOk);
            SendMessageOutcome sent = await alice.Messages.SendMessageAsync(room.RoomId, Guid.CreateVersion7(), "private body").ConfigureAwait(true);
            Assert.True(sent.IsOk);
            await SocketFence.PassAsync(bob).ConfigureAwait(true);
            int bobTimelineBefore = bobTimeline.Count;
            int bobRoomListBefore = bobRoomList.Count;

            OverseeRoomsOutcome listed = await auditor.Oversee.ListOverseeRoomsAsync(Guid.Empty, 50).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, listed.Status);
            Assert.Contains(listed.Rooms, r => r.RoomId == room.RoomId && r.Kind == RoomKind.PrivateChannel);
            _ = Assert.Single(_chatStore.OverseeAuditSnapshot());

            OverseeHistoryOutcome history = await auditor.Oversee.ReadOverseeRoomHistoryAsync(room.RoomId, 0, 50).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, history.Status);
            Assert.Equal("private body", Assert.Single(history.Messages).Body);

            IReadOnlyList<AuditLogEntry> audits = _chatStore.OverseeAuditSnapshot();
            Assert.Equal(2, audits.Count);
            AuditLogEntry readAudit = audits[1];
            Assert.Equal(AuditAction.ChatOverseeRoomRead, readAudit.Action);
            Assert.Equal(_auditorId, readAudit.ActorMemberId);
            Assert.Equal(room.RoomId, readAudit.TargetId);
            Assert.DoesNotContain("private body", readAudit.DetailJson, StringComparison.Ordinal);

            // The auditor is not a member and is not joined to the room group: members see nothing, a later message is not pushed to the auditor.
            await SocketFence.PassAsync(bob).ConfigureAwait(true);
            await SocketFence.PassAsync(auditor).ConfigureAwait(true);
            Assert.Equal(bobTimelineBefore, bobTimeline.Count);
            Assert.Equal(bobRoomListBefore, bobRoomList.Count);
            SyncRoomsOutcome auditorRooms = await auditor.Rooms.SyncRoomsAsync().ConfigureAwait(true);
            Assert.DoesNotContain(auditorRooms.Rooms, r => r.RoomId == room.RoomId);
            SendMessageOutcome later = await alice.Messages.SendMessageAsync(room.RoomId, Guid.CreateVersion7(), "after oversee").ConfigureAwait(true);
            Assert.True(later.IsOk);
            await SocketFence.PassAsync(bob).ConfigureAwait(true);
            await SocketFence.PassAsync(auditor).ConfigureAwait(true);

            Assert.Equal(bobTimelineBefore + 1, bobTimeline.Count);
            Assert.Empty(auditorTimeline);
            Assert.Empty(auditorRoomList);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
            await auditor.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ReadOverseeRoomHistory_ReplyCarriesChips_AndSetReactionByOverseerIsRejected()
    {
        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        SocketSession auditor = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "bob", "bob@chata.vn", "Bob", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(auditor, "auditor", "auditor@chata.vn", "Auditor", "chat-a").ConfigureAwait(true);

            OpenRoomOutcome room = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "chips-ops", "topic", RoomPostPolicy.AllMembers, [_bobId.Value]).ConfigureAwait(true);
            Assert.True(room.IsOk);
            SendMessageOutcome sent = await alice.Messages.SendMessageAsync(room.RoomId, Guid.CreateVersion7(), "co phan ung").ConfigureAwait(true);
            Assert.True(sent.IsOk);
            const string Like = "\U0001F44D";
            Assert.Equal(OpStatus.Ok, await bob.Messages.SetReactionAsync(room.RoomId, sent.MessageId, Like).ConfigureAwait(true));

            OverseeHistoryOutcome first = await auditor.Oversee.ReadOverseeRoomHistoryAsync(room.RoomId, 0, 50).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, first.Status);
            ChatReactionSnapshot chip = Assert.Single(Assert.Single(first.Messages).Reactions!);
            Assert.Equal((Like, 1, false), (chip.Emoji, chip.Count, chip.ReactedByMe));

            OpStatus rejected = await auditor.Messages.SetReactionAsync(room.RoomId, sent.MessageId, Like).ConfigureAwait(true);
            Assert.NotEqual(OpStatus.Ok, rejected);
            // The auditor holds no post permission and no membership: either gate refuses (permission gate Forbidden, or the non-member status of the room kind).
            Assert.Contains(rejected, new[] { OpStatus.Forbidden, ChatDomainPolicy.ResolveNonMemberStatus(RoomKind.PrivateChannel) });

            OverseeHistoryOutcome second = await auditor.Oversee.ReadOverseeRoomHistoryAsync(room.RoomId, 0, 50).ConfigureAwait(true);
            ChatReactionSnapshot after = Assert.Single(Assert.Single(second.Messages).Reactions!);
            Assert.Equal((Like, 1, false), (after.Emoji, after.Count, after.ReactedByMe));
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
            await auditor.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task WildcardOwner_WithoutOverseePermission_IsForbiddenOnBothOpcodes_AndWritesNoAudit()
    {
        SocketSession alice = this.CreateClient();
        SocketSession owner = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "alice", "alice@chata.vn", "Alice", "chat-a").ConfigureAwait(true);
            _ = await this.SignInAsync(owner, "owner", "owner@chata.vn", "Owner", "chat-a").ConfigureAwait(true);
            OpenRoomOutcome room = await alice.Rooms.CreateChannelAsync(RoomKind.PublicChannel, "town-hall").ConfigureAwait(true);
            Assert.True(room.IsOk);

            OverseeRoomsOutcome listed = await owner.Oversee.ListOverseeRoomsAsync(Guid.Empty, 50).ConfigureAwait(true);
            OverseeHistoryOutcome history = await owner.Oversee.ReadOverseeRoomHistoryAsync(room.RoomId, 0, 50).ConfigureAwait(true);

            Assert.Equal(OpStatus.Forbidden, listed.Status);
            Assert.Empty(listed.Rooms);
            Assert.Equal(OpStatus.Forbidden, history.Status);
            Assert.Empty(history.Messages);
            Assert.Empty(_chatStore.OverseeAuditSnapshot());
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await owner.DisposeAsync().ConfigureAwait(true);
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
