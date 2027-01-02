// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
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
using Nx.Socket.Chat.Polls;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection;
using Nx.Socket.Identity.Sessions;
using Xunit;

namespace Nx.Host.Tests.Chat;

/// <summary>End-to-end proof over Nalix WebSocket of what a poll shows to whom, and how often its counts are pushed.</summary>
[Collection("NxHostWebSocket")]
public sealed class ChatPollWebSocketIntegrationTests : IAsyncLifetime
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
    private MemberId _carolId;

    public ChatPollWebSocketIntegrationTests() => _chatStore = new InMemoryChatStore(_time, _identityStore);

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-poll-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);


        _organizationA = OrganizationId.NewVersion7();
        _organizationB = OrganizationId.NewVersion7();
        _aliceId = MemberId.NewVersion7();
        _bobId = MemberId.NewVersion7();
        _auditorId = MemberId.NewVersion7();
        _ownerId = MemberId.NewVersion7();
        _carolId = MemberId.NewVersion7();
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

        await this.SeedMemberAsync(_organizationA, _carolId, "carol@chata.vn", "Carol", OrganizationRole.Member, SystemRoleCatalog.MemberSlug, now).ConfigureAwait(false);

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
    public async Task AnAnonymousPoll_ShowsNoOtherVoter_ToTheAuthorAnAdminOrAnOverseer()
    {
        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        SocketSession owner = this.CreateClient();
        SocketSession auditor = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "alice").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "bob").ConfigureAwait(true);
            _ = await this.SignInAsync(owner, "owner").ConfigureAwait(true);
            _ = await this.SignInAsync(auditor, "auditor").ConfigureAwait(true);

            // Every poll state the three readers get, pushed or answered.
            ConcurrentQueue<object> received = new();
            ConcurrentQueue<ChatPollPush> events = new();
            TaskCompletionSource counted = new(TaskCreationOptions.RunContinuationsAsynchronously);
            foreach (SocketSession reader in new[] { alice, owner, auditor })
            {
                _ = reader.Messages.SubscribeRoomTimeline(push => received.Enqueue(push.Message));
                _ = reader.Polls.SubscribePollChanged(push =>
                {
                    received.Enqueue(push);
                    events.Enqueue(push);
                    if (push.Poll.VoterCount == 1)
                    {
                        _ = counted.TrySetResult();
                    }
                });
            }

            OpenRoomOutcome room = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "lunch", "topic", RoomPostPolicy.AllMembers, [_bobId.Value, _ownerId.Value]).ConfigureAwait(true);
            (OpStatus status, ChatMessageSnapshot? created) = await alice.Polls
                .CreatePollAsync(room.RoomId, Guid.CreateVersion7(), "Where to eat?", ["Pho", "Rice"], multiple: false, anonymous: true, closesAtUnixMs: 0)
                .ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, status);
            Guid message = created!.MessageId;
            received.Enqueue(created);
            Assert.Equal(OpStatus.Ok, (await bob.Polls.VoteAsync(room.RoomId, message, 2).ConfigureAwait(true)).Status);
            _time.Advance(TimeSpan.FromSeconds(2));
            await counted.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

            // A reaction and a pin change the message; its poll stays with it.
            Assert.Equal(OpStatus.Ok, await alice.Messages.SetReactionAsync(room.RoomId, message, "👍").ConfigureAwait(true));
            Assert.Equal(OpStatus.Ok, await alice.Messages.SetMessagePinnedAsync(room.RoomId, message, true).ConfigureAwait(true));

            foreach (SocketSession reader in new[] { alice, owner })
            {
                SyncRoomOutcome synced = await reader.Messages.SyncRoomAsync(room.RoomId, sinceModSeq: 0).ConfigureAwait(true);
                ChatMessageSnapshot polled = Assert.Single(synced.Messages, m => m.MessageId == message);
                Assert.Equal([0, 1], polled.Poll!.Counts);
                Assert.Equal(0, polled.Poll.ViewerMask);
                received.Enqueue(polled);
                received.Enqueue((await reader.Messages.GetRoomHistoryAsync(room.RoomId, 0, 50).ConfigureAwait(true)).Messages.ToArray());
                (_, IReadOnlyList<ChatMessageSnapshot> found) = await reader.Messages.SearchRoomMessagesAsync(room.RoomId, "eat").ConfigureAwait(true);
                Assert.NotEmpty(found);
                received.Enqueue(found.ToArray());
                (_, IReadOnlyList<(Guid MessageId, ChatPollSnapshot Poll)> polls) = await reader.Polls.GetPollsAsync(room.RoomId, [message]).ConfigureAwait(true);
                received.Enqueue(Assert.Single(polls).Poll);
            }

            OverseeHistoryOutcome overseen = await auditor.Oversee.ReadOverseeRoomHistoryAsync(room.RoomId, 0, 50).ConfigureAwait(true);
            ChatMessageSnapshot shown = Assert.Single(overseen.Messages, m => m.MessageId == message);
            Assert.Equal([0, 1], shown.Poll!.Counts);
            received.Enqueue(shown);

            foreach (SocketSession reader in new[] { alice, bob, owner, auditor })
            {
                (OpStatus listed, IReadOnlyList<ChatPollVoterSnapshot> voters, _) = await reader.Polls
                    .ListVotersAsync(room.RoomId, message, 1, Guid.Empty)
                    .ConfigureAwait(true);
                // The overseer is not in the room, so for them there is no such poll.
                Assert.Equal(reader == auditor ? OpStatus.NotFound : OpStatus.Forbidden, listed);
                Assert.Empty(voters);
            }

            Assert.All(events, static push => Assert.Null(push.Poll.ViewerMask));
            Assert.True(received.Count > 8);
            Assert.All(received, item => Assert.DoesNotContain(_bobId.Value.ToString(), JsonSerializer.Serialize(item, item.GetType()), StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
            await owner.DisposeAsync().ConfigureAwait(true);
            await auditor.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task TwentyVotesInOneInterval_ReachTheRoomAsOneEventWithTheFinalCounts()
    {
        SocketSession alice = this.CreateClient();
        List<SocketSession> voters = [];
        try
        {
            _ = await this.SignInAsync(alice, "alice").ConfigureAwait(true);
            foreach (string name in new[] { "bob", "owner", "carol", "auditor" })
            {
                SocketSession voter = this.CreateClient();
                voters.Add(voter);
                _ = await this.SignInAsync(voter, name).ConfigureAwait(true);
            }

            OpenRoomOutcome room = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "busy", "topic", RoomPostPolicy.AllMembers, [_bobId.Value, _ownerId.Value, _carolId.Value, _auditorId.Value]).ConfigureAwait(true);
            (_, ChatMessageSnapshot? created) = await alice.Polls
                .CreatePollAsync(room.RoomId, Guid.CreateVersion7(), "Where?", ["Pho", "Rice"], multiple: false, anonymous: false, closesAtUnixMs: 0)
                .ConfigureAwait(true);
            ConcurrentQueue<ChatPollPush> events = new();
            TaskCompletionSource first = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable subscription = alice.Polls.SubscribePollChanged(push =>
            {
                events.Enqueue(push);
                _ = first.TrySetResult();
            });

            // Every voter changes their choice 5 times, ending on the first option. Within the burst of the handler's
            // rate limit, so no vote waits.
            await Task.WhenAll(voters.Select(async voter =>
            {
                for (int i = 0; i < 5; i++)
                {
                    Assert.Equal(OpStatus.Ok, (await voter.Polls.VoteAsync(room.RoomId, created!.MessageId, i % 2 == 0 ? 1 : 2).ConfigureAwait(false)).Status);
                }
            })).WaitAsync(TimeSpan.FromSeconds(90)).ConfigureAwait(true);
            await SocketFence.PassAsync(alice).ConfigureAwait(true);
            Assert.Empty(events);

            _time.Advance(TimeSpan.FromSeconds(2));
            await first.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
            await SocketFence.PassAsync(alice).ConfigureAwait(true);

            ChatPollPush pushed = Assert.Single(events);
            Assert.Equal([4, 0], pushed.Poll.Counts);
            Assert.Equal(4, pushed.Poll.VoterCount);
            Assert.Null(pushed.Poll.ViewerMask);
            Assert.Equal(1, _chatStore.PollSnapshotReads);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            foreach (SocketSession voter in voters)
            {
                await voter.DisposeAsync().ConfigureAwait(true);
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMemberWhoMayNotSeeTheMessage_GetsNoPollEvent(bool joinedLater)
    {
        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        SocketSession other = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "alice").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "bob").ConfigureAwait(true);
            _ = await this.SignInAsync(other, "carol").ConfigureAwait(true);
            OpenRoomOutcome room = await alice.Rooms.CreateChannelAsync(RoomKind.PrivateChannel, "late", "topic", RoomPostPolicy.AllMembers, joinedLater ? [_bobId.Value] : [_bobId.Value, _carolId.Value]).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, await alice.Rooms.UpdateRoomManagementAsync(room.RoomId, RoomMemberPermissions.All, false, allowNewMemberHistory: false, 0).ConfigureAwait(true));
            (_, ChatMessageSnapshot? created) = await alice.Polls
                .CreatePollAsync(room.RoomId, Guid.CreateVersion7(), "Where?", ["Pho", "Rice"], multiple: false, anonymous: false, closesAtUnixMs: 0)
                .ConfigureAwait(true);
            if (joinedLater)
            {
                Assert.Equal(OpStatus.Ok, await alice.Rooms.AddRoomMembersAsync(room.RoomId, [_carolId.Value]).ConfigureAwait(true));
            }
            else
            {
                Assert.Equal(OpStatus.Ok, await other.Messages.HideMessageForMeAsync(room.RoomId, created!.MessageId).ConfigureAwait(true));
            }

            TaskCompletionSource seen = new(TaskCreationOptions.RunContinuationsAsynchronously);
            ConcurrentQueue<ChatPollPush> unseen = new();
            using IDisposable forBob = bob.Polls.SubscribePollChanged(_ => seen.TrySetResult());
            using IDisposable forOther = other.Polls.SubscribePollChanged(unseen.Enqueue);

            Assert.Equal(OpStatus.Ok, (await alice.Polls.VoteAsync(room.RoomId, created!.MessageId, 1).ConfigureAwait(true)).Status);
            _time.Advance(TimeSpan.FromSeconds(2));

            await seen.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);
            await SocketFence.PassAsync(other).ConfigureAwait(true);
            Assert.Empty(unseen);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
            await other.DisposeAsync().ConfigureAwait(true);
        }
    }

    private Task<string> SignInAsync(SocketSession session, string name)
        => this.SignInAsync(session, name, name + "@chata.vn", name, "chat-a");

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
