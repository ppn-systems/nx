// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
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
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection;
using Nx.Socket.Identity.Sessions;
using Xunit;

namespace Nx.Host.Tests.Chat;

/// <summary>End-to-end proof over Nalix WebSocket that structured mentions reach other clients and that the <c>@all</c> large-channel rule is enforced on the wire.</summary>
[Collection("NxHostWebSocket")]
public sealed class ChatMentionWebSocketIntegrationTests : IAsyncLifetime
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
    private MemberId _aliceId;
    private MemberId _bobId;
    private MemberId _carolId;

    public ChatMentionWebSocketIntegrationTests() => _chatStore = new InMemoryChatStore(_time, _identityStore);

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-mention-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);


        _organizationA = OrganizationId.NewVersion7();
        _aliceId = MemberId.NewVersion7();
        _bobId = MemberId.NewVersion7();
        _carolId = MemberId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();

        await _identityStore.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _organizationA,
            Slug = "mention-a",
            Name = "Mention Organization A",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);

        await _identityStore.EnsureSystemRolesSeededAsync(_organizationA, SystemRoleCatalog.CreateSystemRoles(_organizationA, now)).ConfigureAwait(false);

        await this.SeedMemberAsync(_organizationA, _aliceId, "alice@mentiona.vn", "Alice", OrganizationRole.Member, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, _bobId, "bob@mentiona.vn", "Bob", OrganizationRole.Member, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, _carolId, "carol@mentiona.vn", "Carol", OrganizationRole.Member, now).ConfigureAwait(false);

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
                            Reactions = _chatStore,
                            Administration = _chatStore,
                            Mutations = _chatStore,
                            Oversee = _chatStore,
                            Search = _chatStore,
                            Board = _chatStore,
                            DirectMessagePolicy = _chatStore,
                            SendPrecheck = new InMemorySendPrecheckStore(_chatStore, _chatStore, _identityStore),
                            Friendships = _chatStore,
                            Invitations = _chatStore,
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
    public async Task SendMessage_WithMentionIdsAndMentionAll_OtherClientReceivesStructuredMentionsInTimelineEvent()
    {
        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "alice@mentiona.vn").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "bob@mentiona.vn").ConfigureAwait(true);
            TaskCompletionSource<ChatTimelinePush> bobReceived = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable bobSub = bob.Messages.SubscribeRoomTimeline(p => { _ = bobReceived.TrySetResult(p); });

            OpenRoomOutcome channel = await alice.Rooms.CreateChannelAsync(
                RoomKind.PublicChannel, "mentions", initialMemberIds: [_bobId.Value, _carolId.Value]).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, channel.Status);

            SendMessageOutcome sent = await alice.Messages.SendMessageAsync(
                channel.RoomId,
                Guid.CreateVersion7(),
                "@Bob @all xem giúp",
                mentionIds: [_bobId.Value, _carolId.Value, _bobId.Value],
                mentionAll: true).ConfigureAwait(true);

            Assert.True(sent.IsOk);
            ChatTimelinePush push = await bobReceived.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal(sent.MessageId, push.Message.MessageId);
            Assert.Equal([_bobId.Value, _carolId.Value], push.Message.MentionIds);
            Assert.True(push.Message.MentionAll);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SendMessage_MentionAllByPlainMember_InLargeChannel_ReturnsForbiddenOverTheWire()
    {
        DateTimeOffset now = _time.GetUtcNow();
        List<Guid> fillers = [];
        for (int i = 0; i < ChatDomainPolicy.LargeChannelMemberThreshold - 3; i++)
        {
            MemberId filler = MemberId.NewVersion7();
            await this.SeedMemberAsync(_organizationA, filler, $"filler{i}@mentiona.vn", "Filler " + i, OrganizationRole.Member, now).ConfigureAwait(true);
            fillers.Add(filler.Value);
        }

        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "alice@mentiona.vn").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "bob@mentiona.vn").ConfigureAwait(true);

            // alice (creator) + bob + carol + fillers = LargeChannelMemberThreshold members.
            OpenRoomOutcome channel = await alice.Rooms.CreateChannelAsync(
                RoomKind.PublicChannel, "large", initialMemberIds: [_bobId.Value, _carolId.Value]).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, channel.Status);
            for (int offset = 0; offset < fillers.Count; offset += ChatDomainPolicy.MaxMemberIdsPerRequest)
            {
                OpStatus added = await alice.Rooms.AddRoomMembersAsync(
                    channel.RoomId, [.. fillers.Skip(offset).Take(ChatDomainPolicy.MaxMemberIdsPerRequest)]).ConfigureAwait(true);
                Assert.Equal(OpStatus.Ok, added);
            }

            SendMessageOutcome plain = await bob.Messages.SendMessageAsync(
                channel.RoomId, Guid.CreateVersion7(), "@all hi", mentionAll: true).ConfigureAwait(true);
            Assert.Equal(OpStatus.Forbidden, plain.Status);

            SendMessageOutcome owner = await alice.Messages.SendMessageAsync(
                channel.RoomId, Guid.CreateVersion7(), "@all hi", mentionAll: true).ConfigureAwait(true);
            Assert.True(owner.IsOk);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
        }
    }

    private async Task<string> SignInAsync(
        SocketSession session,
        string email)
    {
        WireHelloOutcome hello = await session.ConnectAndNegotiateAsync().ConfigureAwait(false);
        Assert.True(hello.IsOk);

        SignInWithPasswordOutcome complete = await session.DeviceSessions.SignInWithPasswordAsync(
            "mention-a",
            email,
            "Test-Password-123!",
            Guid.NewGuid(),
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
