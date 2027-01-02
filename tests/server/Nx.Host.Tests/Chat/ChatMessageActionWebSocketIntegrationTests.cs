// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Channels;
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
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection;
using Nx.Socket.Identity.Sessions;
using Xunit;

namespace Nx.Host.Tests.Chat;

/// <summary>End-to-end proof over Nalix WebSocket that edit and recall reach every device in the room with the new kind and <c>ModSeq</c>.</summary>
[Collection("NxHostWebSocket")]
public sealed class ChatMessageActionWebSocketIntegrationTests : IAsyncLifetime
{
    private const string OriginalBody = "original-text-that-must-vanish";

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

    public ChatMessageActionWebSocketIntegrationTests() => _chatStore = new InMemoryChatStore(_time, _identityStore);

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "nx-host-msgaction-tests-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);


        _organizationA = OrganizationId.NewVersion7();
        _aliceId = MemberId.NewVersion7();
        _bobId = MemberId.NewVersion7();
        DateTimeOffset now = _time.GetUtcNow();

        await _identityStore.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = _organizationA,
            Slug = "action-a",
            Name = "Action Organization A",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);

        await _identityStore.EnsureSystemRolesSeededAsync(_organizationA, SystemRoleCatalog.CreateSystemRoles(_organizationA, now)).ConfigureAwait(false);

        await this.SeedMemberAsync(_organizationA, _aliceId, "alice@actiona.vn", "Alice", OrganizationRole.Member, now).ConfigureAwait(false);
        await this.SeedMemberAsync(_organizationA, _bobId, "bob@actiona.vn", "Bob", OrganizationRole.Member, now).ConfigureAwait(false);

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
    public async Task EditMessage_FromOneClient_OtherClientReceivesRoomTimelineEventKindEdited()
    {
        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "alice@actiona.vn").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "bob@actiona.vn").ConfigureAwait(true);
            TaskCompletionSource<ChatTimelinePush> bobEdited = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<ChatTimelinePush> aliceEdited = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable bobSub = bob.Messages.SubscribeRoomTimeline(p => { if (p.Message.EditedAtUnixMs > 0) { _ = bobEdited.TrySetResult(p); } });
            using IDisposable aliceSub = alice.Messages.SubscribeRoomTimeline(p => { if (p.Message.EditedAtUnixMs > 0) { _ = aliceEdited.TrySetResult(p); } });

            OpenRoomOutcome dm = await alice.Rooms.OpenDirectRoomAsync(_bobId.Value).ConfigureAwait(true);
            SendMessageOutcome sent = await alice.Messages.SendMessageAsync(dm.RoomId, Guid.CreateVersion7(), OriginalBody).ConfigureAwait(true);
            Assert.True(sent.IsOk);

            OpStatus status = await alice.Messages.EditMessageAsync(dm.RoomId, sent.MessageId, "đã sửa nội dung").ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            ChatTimelinePush atBob = await bobEdited.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            ChatTimelinePush atAlice = await aliceEdited.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal(sent.MessageId, atBob.Message.MessageId);
            Assert.Equal("đã sửa nội dung", atBob.Message.Body);
            Assert.Equal(2L, atBob.Message.ModSeq);
            Assert.True(atBob.Message.EditedAtUnixMs > 0);
            Assert.Equal(atBob.Message.ModSeq, atAlice.Message.ModSeq);

            // A non-author cannot edit; the status travels back as MutationResult.
            Assert.Equal(OpStatus.Forbidden, await bob.Messages.EditMessageAsync(dm.RoomId, sent.MessageId, "hijack").ConfigureAwait(true));
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task RecallMessage_FromOneClient_OtherClientReceivesRoomTimelineEventKindRecalledWithEmptyBody()
    {
        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(alice, "alice@actiona.vn").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "bob@actiona.vn").ConfigureAwait(true);
            TaskCompletionSource<ChatTimelinePush> bobRecalled = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable bobSub = bob.Messages.SubscribeRoomTimeline(p => { if (p.Message.IsRecalled) { _ = bobRecalled.TrySetResult(p); } });

            OpenRoomOutcome dm = await alice.Rooms.OpenDirectRoomAsync(_bobId.Value).ConfigureAwait(true);
            SendMessageOutcome sent = await alice.Messages.SendMessageAsync(dm.RoomId, Guid.CreateVersion7(), OriginalBody).ConfigureAwait(true);
            Assert.True(sent.IsOk);

            OpStatus status = await alice.Messages.RecallMessageAsync(dm.RoomId, sent.MessageId).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            ChatTimelinePush push = await bobRecalled.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.True(push.Message.IsRecalled);
            Assert.Equal(string.Empty, push.Message.Body);
            Assert.Equal(Guid.Empty, push.Message.AttachmentObjectId);
            Assert.Equal(2L, push.Message.ModSeq);
            Assert.Equal(1L, push.Message.RoomSeq);

            // The recalled row stays in the sync delta as a tombstone with no text.
            SyncRoomOutcome delta = await bob.Messages.SyncRoomAsync(dm.RoomId, sinceModSeq: 0).ConfigureAwait(true);
            ChatMessageSnapshot row = Assert.Single(delta.Messages);
            Assert.True(row.IsRecalled);
            Assert.Equal(string.Empty, row.Body);
            Assert.DoesNotContain(OriginalBody, row.Body, StringComparison.Ordinal);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task HideAndClear_OnOneDevice_PushOnlyTheSameMembersOtherDevice_AndItsNextSyncRemovesTheRows()
    {
        SocketSession deviceA = this.CreateClient();
        SocketSession deviceB = this.CreateClient();
        SocketSession bob = this.CreateClient();
        try
        {
            _ = await this.SignInAsync(deviceA, "alice@actiona.vn").ConfigureAwait(true);
            _ = await this.SignInAsync(deviceB, "alice@actiona.vn").ConfigureAwait(true);
            _ = await this.SignInAsync(bob, "bob@actiona.vn").ConfigureAwait(true);
            OpenRoomOutcome dm = await deviceA.Rooms.OpenDirectRoomAsync(_bobId.Value).ConfigureAwait(true);
            SendMessageOutcome first = await deviceA.Messages.SendMessageAsync(dm.RoomId, Guid.CreateVersion7(), "một").ConfigureAwait(true);
            SendMessageOutcome second = await deviceA.Messages.SendMessageAsync(dm.RoomId, Guid.CreateVersion7(), "hai").ConfigureAwait(true);

            Channel<ChatRoomListPush> atB = Channel.CreateUnbounded<ChatRoomListPush>();
            ConcurrentQueue<ChatRoomListPush> atA = new();
            ConcurrentQueue<ChatRoomListPush> atBob = new();
            TaskCompletionSource bobSawLast = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable subB = deviceB.Rooms.SubscribeRoomListChanged(p => { if (p.ChangeKind == RoomListChangeKind.HistoryHidden) { _ = atB.Writer.TryWrite(p); } });
            using IDisposable subA = deviceA.Rooms.SubscribeRoomListChanged(atA.Enqueue);
            using IDisposable subBob = bob.Rooms.SubscribeRoomListChanged(atBob.Enqueue);
            using IDisposable bobTimeline = bob.Messages.SubscribeRoomTimeline(p => { if (p.Message.Body == "cuối") { _ = bobSawLast.TrySetResult(); } });

            Assert.Equal(OpStatus.Ok, await deviceA.Messages.HideMessageForMeAsync(dm.RoomId, second.MessageId).ConfigureAwait(true));
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
            Assert.Equal(dm.RoomId, (await atB.Reader.ReadAsync(timeout.Token).ConfigureAwait(true)).RoomId);

            SyncRoomOutcome afterHide = await deviceB.Messages.SyncRoomAsync(dm.RoomId, sinceModSeq: long.MaxValue, lowestHeldSeq: 1).ConfigureAwait(true);
            Assert.Equal([second.MessageId], afterHide.HiddenMessageIds);
            Assert.Equal(0L, afterHide.ClearedUpToSeq);
            Assert.Empty(afterHide.Messages);

            Assert.Equal(OpStatus.Ok, await deviceA.Rooms.ClearRoomHistoryAsync(dm.RoomId, first.RoomSeq).ConfigureAwait(true));
            Assert.Equal(dm.RoomId, (await atB.Reader.ReadAsync(timeout.Token).ConfigureAwait(true)).RoomId);

            SyncRoomOutcome afterClear = await deviceB.Messages.SyncRoomAsync(dm.RoomId, sinceModSeq: long.MaxValue, lowestHeldSeq: 1).ConfigureAwait(true);
            Assert.Equal(first.RoomSeq, afterClear.ClearedUpToSeq);
            Assert.Equal([second.MessageId], afterClear.HiddenMessageIds);

            // The same request again changes nothing, so no device is told.
            Assert.Equal(OpStatus.Ok, await deviceA.Rooms.ClearRoomHistoryAsync(dm.RoomId, first.RoomSeq).ConfigureAwait(true));

            // A later message reaches the other member after anything the hide or the clear could have sent.
            Assert.True((await deviceA.Messages.SendMessageAsync(dm.RoomId, Guid.CreateVersion7(), "cuối").ConfigureAwait(true)).IsOk);
            await bobSawLast.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
            Assert.DoesNotContain(atBob, static p => p.ChangeKind == RoomListChangeKind.HistoryHidden);
            Assert.DoesNotContain(atA, static p => p.ChangeKind == RoomListChangeKind.HistoryHidden);
            Assert.Equal(0, atB.Reader.Count);

            SyncRoomOutcome bobs = await bob.Messages.SyncRoomAsync(dm.RoomId, sinceModSeq: 0, lowestHeldSeq: 1).ConfigureAwait(true);
            Assert.Empty(bobs.HiddenMessageIds);
            Assert.Equal(0L, bobs.ClearedUpToSeq);
            Assert.Equal(3, bobs.Messages.Count);
        }
        finally
        {
            await deviceA.DisposeAsync().ConfigureAwait(true);
            await deviceB.DisposeAsync().ConfigureAwait(true);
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
            "action-a",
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
