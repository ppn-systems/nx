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
using Nx.Socket.Identity;
using Nx.Socket.Session;
using Testcontainers.PostgreSql;
using Xunit;

namespace Nx.Host.Tests;

[Trait("Category", "Integration")]
[Collection("NxHostWebSocket")]
public sealed class PostgresHostWebSocketIntegrationTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:17-alpine")
        .Build();

    private string _tempDir = string.Empty;
    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private NxHostRuntime? _runtime;
    private Uri _wsUri = new("ws://127.0.0.1:57320/ws/");
    private string _serverPublicKeyHex = string.Empty;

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
        PostgresIdentityStore store = new(_runtimeDataSource);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        OrganizationId orgId = OrganizationId.NewVersion7();
        MemberId memberId = MemberId.NewVersion7();
        await store.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = orgId,
            RegistryOrganizationId = "reg-pg-ws",
            Slug = "pg-ws",
            Name = "PG WS Org",
            Status = OrganizationStatus.Active,
            AllowedGoogleDomains = ["pgws.vn"],
            CreatedAt = now,
        }).ConfigureAwait(false);

        await store.CreateInvitedMemberAsync(
            orgId,
            new MemberRecord
            {
                OrganizationId = orgId,
                Id = memberId,
                DisplayName = "PG User",
                EmailNormalized = "user@pgws.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Invited,
                CreatedAt = now,
            },
            new AccountInviteRecord
            {
                OrganizationId = orgId,
                Id = InviteId.NewVersion7(),
                MemberId = memberId,
                EmailNormalized = "user@pgws.vn",
                TokenHash = SHA256.HashData(Encoding.UTF8.GetBytes("inv")),
                ExpiresAt = now.AddDays(7),
                CreatedBy = memberId,
                CreatedAt = now,
            }).ConfigureAwait(false);

        InMemoryTenantRegistry registry = new("Development", TimeProvider.System);
        registry.RegisterOrganization(new RegistryOrganization
        {
            RegistryOrganizationId = "reg-pg-ws",
            Status = RegistryOrganizationStatus.Registered,
            DisplayName = "PG WS Org",
            Mode = RegistryDeploymentMode.Saas,
            Entitlements = new RegistryEntitlements(100, true, 365),
            IssuedAt = now,
        });
        registry.RegisterAccount("reg-pg-ws", "google", "sub-pgws", new RegistryAccount
        {
            RegistryAccountId = "sub-pgws",
            Status = RegistryAccountStatus.Registered,
            IssuedAt = now,
        });

        _tempDir = Path.Combine(Path.GetTempPath(), "nx-pg-host-" + Guid.NewGuid().ToString("N"));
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
            ServerId = "srv-pg-ws",
        };

        CachingTenantRegistryDecorator cachingRegistry = new(registry, TimeProvider.System);
        ConnectionNonceStore nonceStore = new(TimeProvider.System);
        SandboxOidcVerifier oidc = new("Development");

        _runtime = Startup.BuildHost(
            options,
            NullLogger.Instance,
            realtime =>
            {
                IdentitySessionService service = new(
                    store,
                    oidc,
                    cachingRegistry,
                    nonceStore,
                    realtime,
                    new UuidV7IdGenerator(),
                    TimeProvider.System,
                    NullLogger<IdentitySessionService>.Instance,
                    "srv-pg-ws");
                return (service, nonceStore.ClearConnection);
            });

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
    public async Task WebSocketSignInAndSessionRotation_WithRealPostgres_PersistsAndRotates()
    {
        Guid deviceId = Guid.NewGuid();
        string token1;

        NxSocketSession c1 = new(new NxSocketOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "pg-e2e",
        });
        try
        {
            Assert.True((await c1.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            BeginSignInOutcome begin = await c1.BeginOidcSignInAsync(OidcProvider.Google).ConfigureAwait(true);
            Assert.True(begin.IsOk);

            CompleteSignInOutcome complete = await c1.CompleteOidcSignInAsync(
                OidcProvider.Google,
                $"sandbox|google|sub-pgws|user@pgws.vn|PG User|{begin.Nonce}",
                string.Empty,
                string.Empty,
                string.Empty,
                deviceId,
                "PG Client").ConfigureAwait(true);
            Assert.True(complete.IsOk);
            token1 = complete.SessionToken;
        }
        finally
        {
            await c1.DisposeAsync().ConfigureAwait(true);
        }

        NxSocketSession c2 = new(new NxSocketOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "pg-e2e",
        });
        try
        {
            Assert.True((await c2.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            SessionAuthOutcome auth = await c2.AuthenticateSessionAsync(token1, deviceId).ConfigureAwait(true);
            Assert.True(auth.IsOk);
            Assert.NotEqual(token1, auth.RotatedSessionToken);
        }
        finally
        {
            await c2.DisposeAsync().ConfigureAwait(true);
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
