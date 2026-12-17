// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Nx.Abstractions.Identifiers;
using Nx.Abstractions.Registry;
using Nx.Application.Chat;
using Nx.Application.Identity;
using Nx.Contracts.Common;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Host.Configuration;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Oidc;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Registry;
using Nx.Socket.Chat;
using Nx.Socket.Identity;
using Nx.Socket.Session;
using Testcontainers.PostgreSql;
using Xunit;

namespace Nx.Host.Tests;

[Trait("Category", "Integration")]
[Collection("NxHostWebSocket")]
public sealed class PostgresChatWebSocketIntegrationTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .Build();

    private string _tempDir = string.Empty;
    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private NxHostRuntime? _runtime;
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

        PostgresIdentityStore identityStore = new(_runtimeDataSource);
        PostgresChatStore chatStore = new(_runtimeDataSource);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        OrganizationId orgId = OrganizationId.NewVersion7();
        _aliceId = MemberId.NewVersion7();
        _bobId = MemberId.NewVersion7();

        await identityStore.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = orgId,
            RegistryOrganizationId = "reg-pg-chat",
            Slug = "pg-chat",
            Name = "PG Chat Org",
            Status = OrganizationStatus.Active,
            AllowedGoogleDomains = ["pgchat.vn"],
            CreatedAt = now,
        }).ConfigureAwait(false);

        await SeedInvitedAsync(identityStore, orgId, _aliceId, "alice@pgchat.vn", "Alice", now).ConfigureAwait(false);
        await SeedInvitedAsync(identityStore, orgId, _bobId, "bob@pgchat.vn", "Bob", now).ConfigureAwait(false);

        InMemoryTenantRegistry registry = new("Development", TimeProvider.System);
        registry.RegisterOrganization(new RegistryOrganization
        {
            RegistryOrganizationId = "reg-pg-chat",
            Status = RegistryOrganizationStatus.Registered,
            DisplayName = "PG Chat Org",
            Mode = RegistryDeploymentMode.Saas,
            Entitlements = new RegistryEntitlements(100, true, 365),
            IssuedAt = now,
        });
        registry.RegisterAccount("reg-pg-chat", "google", "sub-pg-alice", new RegistryAccount
        {
            RegistryAccountId = "sub-pg-alice",
            Status = RegistryAccountStatus.Registered,
            IssuedAt = now,
        });
        registry.RegisterAccount("reg-pg-chat", "google", "sub-pg-bob", new RegistryAccount
        {
            RegistryAccountId = "sub-pg-bob",
            Status = RegistryAccountStatus.Registered,
            IssuedAt = now,
        });

        _tempDir = Path.Combine(Path.GetTempPath(), "nx-pg-chat-" + Guid.NewGuid().ToString("N"));
        _ = Directory.CreateDirectory(_tempDir);
        ushort port = AllocateFreeTcpPort();
        _wsUri = new Uri($"ws://127.0.0.1:{port}/ws/");

        NxHostOptions options = new()
        {
            EnvironmentName = "Development",
            WebSocketHost = "127.0.0.1",
            WebSocketPort = port,
            WebSocketPath = "/ws/",
            CertificatePath = Path.Combine(_tempDir, "host.cert"),
            ServerId = "srv-pg-chat",
        };

        CachingTenantRegistryDecorator cachingRegistry = new(registry, TimeProvider.System);
        ConnectionNonceStore nonceStore = new(TimeProvider.System);
        SandboxOidcVerifier oidc = new("Development");
        UuidV7IdGenerator idGenerator = new();

        _runtime = Startup.BuildHost(
            options,
            NullLogger.Instance,
            realtime =>
            {
                IdentitySessionService service = new(
                    identityStore,
                    oidc,
                    cachingRegistry,
                    nonceStore,
                    realtime,
                    idGenerator,
                    TimeProvider.System,
                    NullLogger<IdentitySessionService>.Instance,
                    "srv-pg-chat");
                return (service, nonceStore.ClearConnection);
            },
            chatFactory: realtime => new ChatRoomService(
                chatStore,
                identityStore,
                realtime,
                idGenerator,
                TimeProvider.System,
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
    public async Task DirectChatAndHistory_WithRealPostgres_WorksEndToEndOverWebSocket()
    {
        NxSocketSession alice = this.CreateClient();
        NxSocketSession bob = this.CreateClient();

        try
        {
            await SignInAsync(alice, "sub-pg-alice", "alice@pgchat.vn", "Alice").ConfigureAwait(true);
            await SignInAsync(bob, "sub-pg-bob", "bob@pgchat.vn", "Bob").ConfigureAwait(true);

            TaskCompletionSource<ChatTimelinePush> bobPushTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            using IDisposable bobSub = bob.SubscribeRoomTimeline(p => _ = bobPushTcs.TrySetResult(p));

            OpenRoomOutcome dm = await alice.OpenDirectRoomAsync(_bobId.Value).ConfigureAwait(true);
            Assert.True(dm.IsOk);

            SendMessageOutcome m1 = await alice.SendMessageAsync(dm.RoomId, Guid.CreateVersion7(), "Tin nhắn Postgres 1").ConfigureAwait(true);
            Assert.True(m1.IsOk);
            Assert.Equal(1L, m1.RoomSeq);

            ChatTimelinePush pushed = await bobPushTcs.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(true);
            Assert.Equal("Tin nhắn Postgres 1", pushed.Message.Body);

            SendMessageOutcome m2 = await bob.SendMessageAsync(
                dm.RoomId,
                Guid.CreateVersion7(),
                "Trả lời trích dẫn",
                replyToMessageId: m1.MessageId).ConfigureAwait(true);
            Assert.True(m2.IsOk);
            Assert.Equal(2L, m2.RoomSeq);

            RoomHistoryOutcome history = await alice.GetRoomHistoryAsync(dm.RoomId, beforeRoomSeq: 2L, limit: 10).ConfigureAwait(true);
            Assert.True(history.IsOk);
            Assert.False(history.HasMore);
            ChatMessageSnapshot item = Assert.Single(history.Messages);
            Assert.Equal(1L, item.RoomSeq);
            Assert.Equal("Tin nhắn Postgres 1", item.Body);
        }
        finally
        {
            await alice.DisposeAsync().ConfigureAwait(true);
            await bob.DisposeAsync().ConfigureAwait(true);
        }
    }

    private NxSocketSession CreateClient()
        => new(new NxSocketOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "pg-chat-e2e",
        });

    private static async Task SignInAsync(NxSocketSession session, string subject, string email, string displayName)
    {
        Assert.True((await session.ConnectAndNegotiateAsync().ConfigureAwait(false)).IsOk);
        BeginSignInOutcome begin = await session.BeginOidcSignInAsync(OidcProvider.Google).ConfigureAwait(false);
        Assert.True(begin.IsOk);

        CompleteSignInOutcome complete = await session.CompleteOidcSignInAsync(
            OidcProvider.Google,
            $"sandbox|google|{subject}|{email}|{displayName}|{begin.Nonce}",
            string.Empty,
            string.Empty,
            string.Empty,
            Guid.NewGuid(),
            "PG Chat Client").ConfigureAwait(false);
        Assert.True(complete.IsOk);
    }

    private static Task SeedInvitedAsync(
        PostgresIdentityStore store,
        OrganizationId orgId,
        MemberId memberId,
        string email,
        string displayName,
        DateTimeOffset now)
        => store.CreateInvitedMemberAsync(
            orgId,
            new MemberRecord
            {
                OrganizationId = orgId,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = email,
                Role = OrganizationRole.Member,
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
            });

    private static ushort AllocateFreeTcpPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        ushort port = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
