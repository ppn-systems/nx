// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Nalix.Codec.Security.Hashing;
using Npgsql;
using Nx.Application.Identity.Members;
using Nx.Application.Identity.Roles;
using Nx.Application.Identity.Sessions;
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
using Nx.Socket.Connection;
using Nx.Socket.Identity.Sessions;
using Xunit;

namespace Nx.Host.Tests.Composition;

[Trait("Category", "Integration")]
[Collection("NxHostWebSocket")]
public sealed class PostgresHostWebSocketIntegrationTests : IAsyncLifetime
{
    private readonly PostgresTestDatabase _postgres = new();

    private string _tempDir = string.Empty;
    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private HostRuntime? _runtime;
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
        PostgresIdentityStores store = new(_runtimeDataSource);

        DateTimeOffset now = DateTimeOffset.UtcNow;
        OrganizationId organizationId = OrganizationId.NewVersion7();
        MemberId memberId = MemberId.NewVersion7();
        await store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organizationId,
            Slug = "pg-ws",
            Name = "PG WS Organization",
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);

        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organizationId, now);
        await store.Roles.EnsureSystemRolesSeededAsync(organizationId, systemRoles).ConfigureAwait(false);
        RoleId memberRoleId = default;
        for (int i = 0; i < systemRoles.Count; i++)
        {
            if (string.Equals(systemRoles[i].Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal))
            {
                memberRoleId = systemRoles[i].Id;
                break;
            }
        }

        TestPbkdf2Config.EnsureFastIterations();
        string passwordHash = Pbkdf2.Encoded.Hash("Test-Password-123!");
        await store.Credentials.CreateProvisionedMemberAsync(
            organizationId,
            new MemberRecord
            {
                OrganizationId = organizationId,
                Id = memberId,
                DisplayName = "PG User",
                EmailNormalized = "user@pgws.vn",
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

        _tempDir = Path.Combine(Path.GetTempPath(), "nx-pg-host-" + Guid.NewGuid().ToString("N"));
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
                MemberPermissionResolver permissionResolver = new(store.Roles, store.RoleBatch, store.Members, realtime.Publisher, TimeProvider.System);
                MemberAccountService members = new(store.Members, store.Credentials, store.Roles, store.Sessions, realtime.Publisher, TimeProvider.System, new InMemoryStorageObjectStore(), new InMemoryPushDeviceRegistry(), store.Organizations);
                OrganizationRbacService rbac = new(store.Roles, store.Members, permissionResolver, realtime.Publisher, TimeProvider.System);
                IdentitySessionService service = new(
                    store.Organizations,
                    store.Members,
                    store.Sessions,
                    authThrottle,
                    permissionResolver,
                    realtime.Publisher,
                    TimeProvider.System,
                    NullLogger<IdentitySessionService>.Instance,
                    new InMemoryPushDeviceRegistry(),
                    store.AuditWriter);

                return new HostServices
                {
                    Identity = new IdentityServices
                    {
                        Sessions = service,
                        Members = members,
                        Rbac = rbac,
                        PermissionResolver = permissionResolver,
                        OnConnectionRemoved = authThrottle.ClearConnection,
                    },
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
    public async Task RunAsync_PrivilegedDatabaseRoleOutsideDevelopment_ExitsBeforeMigrating()
    {
        PostgresTestDatabase empty = new(empty: true);
        await empty.StartAsync().ConfigureAwait(true);
        int exitCode = Environment.ExitCode;
        try
        {
            using CancellationTokenSource cts = new(TimeSpan.FromSeconds(30));
            HostOptions options = new() { PostgresConnectionString = empty.GetConnectionString() };

            await PostgresHost.RunAsync(options, NullLoggerFactory.Instance, NullLogger.Instance, cts).ConfigureAwait(true);

            Assert.Equal(78, Environment.ExitCode);
            NpgsqlDataSource dataSource = PostgresDataSourceFactory.Create(empty.GetConnectionString());
            await using (dataSource.ConfigureAwait(true))
            {
                using NpgsqlCommand count = dataSource.CreateCommand("SELECT count(*) FROM pg_tables WHERE schemaname = 'public';");
                Assert.Equal(0L, await count.ExecuteScalarAsync().ConfigureAwait(true));
            }
        }
        finally
        {
            Environment.ExitCode = exitCode;
            await empty.DisposeAsync().ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task WebSocketSignInAndSessionRotation_WithRealPostgres_PersistsAndRotates()
    {
        Guid deviceId = Guid.NewGuid();
        string token1;

        SocketSession c1 = new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "pg-e2e",
        });
        try
        {
            Assert.True((await c1.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            SignInWithPasswordOutcome complete = await c1.DeviceSessions.SignInWithPasswordAsync(
                "pg-ws",
                "user@pgws.vn",
                "Test-Password-123!",
                deviceId,
                "PG Client").ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, complete.Status);
            token1 = complete.SessionToken;
        }
        finally
        {
            await c1.DisposeAsync().ConfigureAwait(true);
        }

        SocketSession c2 = new(new SocketSessionOptions
        {
            WebSocketUri = _wsUri,
            ServerPublicKeyHex = _serverPublicKeyHex,
            Platform = ClientPlatform.Windows,
            Build = "pg-e2e",
        });
        try
        {
            Assert.True((await c2.ConnectAndNegotiateAsync().ConfigureAwait(true)).IsOk);
            SessionAuthOutcome auth = await c2.DeviceSessions.AuthenticateSessionAsync(token1, deviceId).ConfigureAwait(true);
            Assert.Equal(OpStatus.Ok, auth.Status);
            Assert.NotEqual(token1, auth.RotatedSessionToken);
        }
        finally
        {
            await c2.DisposeAsync().ConfigureAwait(true);
        }
    }
}
