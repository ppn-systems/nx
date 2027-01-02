// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Nalix.Codec.Security.Hashing;
using Npgsql;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
using Nx.Contracts.Chat.Messages;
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
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Identity;
using Nx.Server.TestDoubles.Storage;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection;
using Nx.Socket.Identity.Sessions;
using Xunit;

namespace Nx.Host.Tests.Chat;

[Trait("Category", "Integration")]
[Collection("NxHostWebSocket")]
public sealed class PostgresChatWebSocketIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new();

    private string _tempDir = string.Empty;
    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private HostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57340/ws/");
    private string _serverPublicKeyHex = string.Empty;
    private MemberId _aliceId;
    private MemberId _bobId;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConn = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(adminConn);
        await SqlMigrationRunner.MigrateAsync(_adminDataSource).ConfigureAwait(false);

        NpgsqlConnection conn = await _adminDataSource.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(
                """
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                        CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                    END IF;
                END
                $$;
                """,
                conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        NpgsqlConnectionStringBuilder runtimeConn = new(adminConn)
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeConn.ConnectionString);

        PostgresIdentityStores identityStore = new(_runtimeDataSource);
        ChatStores chatStores = ChatComposition.CreateStores(_runtimeDataSource);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        OrganizationId organizationId = OrganizationId.NewVersion7();
        _aliceId = MemberId.NewVersion7();
        _bobId = MemberId.NewVersion7();

        await identityStore.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organizationId,
            Slug = "pg-chat",
            Name = "PG Chat Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);

        await identityStore.Roles.EnsureSystemRolesSeededAsync(organizationId, SystemRoleCatalog.CreateSystemRoles(organizationId, now)).ConfigureAwait(false);

        await SeedProvisionedAsync(identityStore, organizationId, _aliceId, "alice@pgchat.vn", "Alice", now).ConfigureAwait(false);
        await SeedProvisionedAsync(identityStore, organizationId, _bobId, "bob@pgchat.vn", "Bob", now).ConfigureAwait(false);

        _tempDir = Path.Combine(Path.GetTempPath(), "nx-pg-chat-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);

        HostOptions Options(ushort port) => new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
        };

        ConnectionAuthThrottle authThrottle = new();

        (_runtime, _wsUri) = await TestHost.StartAsync(port => TestHost.Build(
            Options(port),
            NullLogger.Instance,
            realtime =>
            {
                TestPbkdf2Config.EnsureFastIterations();
                MemberPermissionResolver permissionResolver = new(identityStore.Roles, identityStore.RoleBatch, identityStore.Members, realtime.Publisher, TimeProvider.System);
                MemberAccountService members = new(identityStore.Members, identityStore.Credentials, identityStore.Roles, identityStore.Sessions, realtime.Publisher, TimeProvider.System, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), identityStore.Organizations);
                OrganizationRbacService rbac = new(identityStore.Roles, identityStore.Members, permissionResolver, realtime.Publisher, TimeProvider.System);
                IdentitySessionService service = new(
                    identityStore.Organizations,
                    identityStore.Members,
                    identityStore.Sessions,
                    authThrottle,
                    permissionResolver,
                    realtime.Publisher,
                    TimeProvider.System,
                    NullLogger<IdentitySessionService>.Instance,
                    new InMemoryPushDeviceRegistry(),
                    identityStore.AuditWriter);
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
                        chatStores,
                        identityStore.Members,
                        realtime.Publisher,
                        TimeProvider.System,
                        NullLogger.Instance,
                        new InMemoryStorageObjectStore(),
                        realtime.Presence),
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

        if (_runtimeDataSource is not null)
        {
            await _runtimeDataSource.DisposeAsync().ConfigureAwait(false);
        }

        if (_adminDataSource is not null)
        {
            await _adminDataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);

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
    public async Task ClearForEveryone_AMemberWithTheRoomOpenIsTold_AndOneWhoWasOfflineLosesItAtTheNextSync()
    {
        SocketSession alice = this.CreateClient();
        SocketSession bobOnline = this.CreateClient();
        SocketSession bobLater = this.CreateClient();
        try
        {
            await SignInAsync(alice, "sub-pg-alice", "alice@pgchat.vn", "Alice").ConfigureAwait(true);
            await SignInAsync(bobOnline, "sub-pg-bob", "bob@pgchat.vn", "Bob").ConfigureAwait(true);

            OpenRoomOutcome room = await alice.Rooms
                .CreateChannelAsync(RoomKind.PrivateChannel, "Lớp 10A", initialMemberIds: [_bobId.Value])
                .ConfigureAwait(true);
            Assert.True(room.IsOk);
            Assert.True((await alice.Messages.SendMessageAsync(room.RoomId, Guid.CreateVersion7(), "một").ConfigureAwait(true)).IsOk);
            SendMessageOutcome second = await alice.Messages.SendMessageAsync(room.RoomId, Guid.CreateVersion7(), "hai").ConfigureAwait(true);

            TaskCompletionSource<Guid> hidden = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable sub = bobOnline.Rooms.SubscribeRoomListChanged(p =>
            {
                if (p.ChangeKind == RoomListChangeKind.HistoryHidden)
                {
                    _ = hidden.TrySetResult(p.RoomId);
                }
            });
            TaskCompletionSource<string> systemLine = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable timeline = bobOnline.Messages.SubscribeRoomTimeline(p =>
            {
                if (p.Message.Kind == MessageKind.System)
                {
                    _ = systemLine.TrySetResult(p.Message.Body);
                }
            });

            // A plain member may not.
            Assert.Equal(OpStatus.Forbidden, await bobOnline.Rooms.ClearRoomHistoryForEveryoneAsync(room.RoomId, second.RoomSeq).ConfigureAwait(true));
            Assert.Equal(OpStatus.Ok, await alice.Rooms.ClearRoomHistoryForEveryoneAsync(room.RoomId, second.RoomSeq).ConfigureAwait(true));

            Assert.Equal(room.RoomId, await hidden.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true));
            Assert.Equal(RoomSystemEventCodes.HistoryCleared, await systemLine.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true));
            SyncRoomOutcome open = await bobOnline.Messages.SyncRoomAsync(room.RoomId, sinceModSeq: long.MaxValue, lowestHeldSeq: 1).ConfigureAwait(true);
            Assert.Equal(second.RoomSeq, open.ClearedUpToSeq);

            await SignInAsync(bobLater, "sub-pg-bob-2", "bob@pgchat.vn", "Bob").ConfigureAwait(true);
            SyncRoomOutcome later = await bobLater.Messages.SyncRoomAsync(room.RoomId, sinceModSeq: 0, lowestHeldSeq: 1).ConfigureAwait(true);
            Assert.Equal(second.RoomSeq, later.ClearedUpToSeq);
            Assert.Equal([second.RoomSeq + 1], [.. later.Messages.Select(static m => m.RoomSeq)]);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bobOnline.DisposeAsync().ConfigureAwait(true);
            await bobLater.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task ClearForBoth_InADirectChat_ByEitherPerson_ReachesThePeerWhoWasOffline()
    {
        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();
        try
        {
            await SignInAsync(alice, "sub-pg-alice", "alice@pgchat.vn", "Alice").ConfigureAwait(true);
            OpenRoomOutcome dm = await alice.Rooms.OpenDirectRoomAsync(_bobId.Value).ConfigureAwait(true);
            Assert.True(dm.IsOk);
            SendMessageOutcome sent = await alice.Messages.SendMessageAsync(dm.RoomId, Guid.CreateVersion7(), "một").ConfigureAwait(true);
            Assert.True(sent.IsOk);

            Assert.Equal(OpStatus.Ok, await alice.Rooms.ClearRoomHistoryForEveryoneAsync(dm.RoomId, sent.RoomSeq).ConfigureAwait(true));

            // Bob was not connected: the next sync hides what was cleared.
            await SignInAsync(bob, "sub-pg-bob", "bob@pgchat.vn", "Bob").ConfigureAwait(true);
            SyncRoomOutcome later = await bob.Messages.SyncRoomAsync(dm.RoomId, sinceModSeq: 0, lowestHeldSeq: 1).ConfigureAwait(true);
            Assert.Equal(sent.RoomSeq, later.ClearedUpToSeq);
            Assert.Equal([sent.RoomSeq + 1], [.. later.Messages.Select(static m => m.RoomSeq)]);

            // The other person of the chat may clear too.
            Assert.Equal(OpStatus.Ok, await bob.Rooms.ClearRoomHistoryForEveryoneAsync(dm.RoomId, sent.RoomSeq + 1).ConfigureAwait(true));
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task DirectChatAndHistory_WithRealPostgres_WorksEndToEndOverWebSocket()
    {
        SocketSession alice = this.CreateClient();
        SocketSession bob = this.CreateClient();

        try
        {
            await SignInAsync(alice, "sub-pg-alice", "alice@pgchat.vn", "Alice").ConfigureAwait(true);
            await SignInAsync(bob, "sub-pg-bob", "bob@pgchat.vn", "Bob").ConfigureAwait(true);

            TaskCompletionSource<ChatTimelinePush> bobPushTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable bobSub = bob.Messages.SubscribeRoomTimeline(p => _ = bobPushTcs.TrySetResult(p));

            OpenRoomOutcome dm = await alice.Rooms.OpenDirectRoomAsync(_bobId.Value).ConfigureAwait(true);
            Assert.True(dm.IsOk);

            SendMessageOutcome m1 = await alice.Messages.SendMessageAsync(dm.RoomId, Guid.CreateVersion7(), "Tin nhắn Postgres 1").ConfigureAwait(true);
            Assert.True(m1.IsOk);
            Assert.Equal(1L, m1.RoomSeq);

            ChatTimelinePush pushed = await bobPushTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal("Tin nhắn Postgres 1", pushed.Message.Body);

            SendMessageOutcome m2 = await bob.Messages.SendMessageAsync(
                dm.RoomId,
                Guid.CreateVersion7(),
                "Trả lời trích dẫn",
                replyToMessageId: m1.MessageId).ConfigureAwait(true);
            Assert.True(m2.IsOk);
            Assert.Equal(2L, m2.RoomSeq);

            RoomHistoryOutcome history = await alice.Messages.GetRoomHistoryAsync(dm.RoomId, beforeRoomSeq: 2L, limit: 10).ConfigureAwait(true);
            Assert.True(history.IsOk);
            Assert.False(history.HasMore);
            ChatMessageSnapshot item = Assert.Single(history.Messages);
            Assert.Equal(1L, item.RoomSeq);
            Assert.Equal("Tin nhắn Postgres 1", item.Body);

            RoomHistoryOutcome around = await alice.Messages.GetRoomHistoryAroundAsync(dm.RoomId, m1.MessageId, limit: 10).ConfigureAwait(true);
            Assert.True(around.IsOk);
            Assert.Equal(6L, around.BeforeRoomSeq);
            Assert.Equal([1L, 2L], [.. around.Messages.Select(static m => m.RoomSeq)]);

            RoomHistoryOutcome nothing = await alice.Messages.GetRoomHistoryAroundAsync(dm.RoomId, Guid.CreateVersion7(), limit: 10).ConfigureAwait(true);
            Assert.True(nothing.IsOk);
            Assert.Equal(0L, nothing.BeforeRoomSeq);
            Assert.Empty(nothing.Messages);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
        }
    }

    private SocketSession CreateClient()
        => new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "pg-chat-e2e",
        });

    private static async Task SignInAsync(SocketSession session, string subject, string email, string displayName)
    {
        _ = subject;
        _ = displayName;
        Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(false)).IsOk);
        SignInWithPasswordOutcome complete = await session.DeviceSessions.SignInWithPasswordAsync(
            "pg-chat",
            email,
            "Test-Password-123!",
            Guid.NewGuid(),
            "PG Chat Client").ConfigureAwait(false);
        Assert.Equal(OpStatus.Ok, complete.Status);
    }

    private static async Task SeedProvisionedAsync(
        PostgresIdentityStores store,
        OrganizationId organizationId,
        MemberId memberId,
        string email,
        string displayName,
        DateTimeOffset now)
    {
        IReadOnlyList<OrganizationRoleDefinition> roles = await store.Roles.ListOrganizationRolesAsync(organizationId).ConfigureAwait(false);
        RoleId memberRoleId = default;
        for (int i = 0; i < roles.Count; i++)
        {
            if (string.Equals(roles[i].Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))
            {
                memberRoleId = roles[i].Id;
                break;
            }
        }

        string passwordHash = Pbkdf2.Encoded.Hash("Test-Password-123!");
        await store.Credentials.CreateProvisionedMemberAsync(
            organizationId,
            new MemberRecord
            {
                OrganizationId = organizationId,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = email,
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = passwordHash,
                CreatedAt = now,
            },
            [new MemberRoleAssignment(memberRoleId, null)],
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
