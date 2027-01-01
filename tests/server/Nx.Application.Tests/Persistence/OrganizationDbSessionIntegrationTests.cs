// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Infrastructure.Persistence;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Persistence;

[Trait("Category", "Integration")]
public sealed class OrganizationDbSessionIntegrationTests : IAsyncLifetime
{
    private const string MemberProbe = "SELECT organization_id FROM member;";

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private OrganizationId _organizationA;
    private OrganizationId _organizationB;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);
        string adminConnStr = _postgres.GetConnectionString();
        _adminDataSource = PostgresDataSourceFactory.Create(adminConnStr);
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
                CREATE SEQUENCE nx_test_probe_seq;
                GRANT USAGE ON SEQUENCE nx_test_probe_seq TO nx_runtime;
                """,
                conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        NpgsqlConnectionStringBuilder runtimeBuilder = new(adminConnStr)
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
            MaxPoolSize = 1,
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(
            runtimeBuilder.ConnectionString,
            new PostgresDataSourceOptions { MaxAutoPrepare = 16, AutoPrepareMinUsages = 2 });

        PostgresIdentityStores identityStore = new(_runtimeDataSource);
        DateTimeOffset now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);
        _organizationA = OrganizationId.NewVersion7();
        _organizationB = OrganizationId.NewVersion7();
        await SeedActiveMemberAsync(identityStore, _organizationA, "sess-a", MemberId.NewVersion7(), "Alice A", now).ConfigureAwait(false);
        await SeedActiveMemberAsync(identityStore, _organizationB, "sess-b", MemberId.NewVersion7(), "Bob B", now).ConfigureAwait(false);
    }

    public async Task DisposeAsync()
    {
        if (_runtimeDataSource is not null)
        {
            await _runtimeDataSource.DisposeAsync().ConfigureAwait(false);
        }

        if (_adminDataSource is not null)
        {
            await _adminDataSource.DisposeAsync().ConfigureAwait(false);
        }

        await _postgres.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task OpenAsync_AlternatingOrganizationsOnSinglePooledConnection_ReturnsOnlyOwnRows()
    {
        HashSet<int> pids = [];
        for (int i = 0; i < 8; i++)
        {
            OrganizationId organization = i % 2 == 0 ? _organizationA : _organizationB;
            OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_runtimeDataSource!, organization).ConfigureAwait(true);
            await using (db.ConfigureAwait(true))
            {
                using NpgsqlCommand cmd = new(MemberProbe, db.Connection, db.Transaction);
                List<Guid> ids = await ReadIdsAsync(cmd).ConfigureAwait(true);
                Assert.Equal([organization.Value], ids);
                _ = pids.Add(await BackendPidAsync(db).ConfigureAwait(true));
            }
        }

        _ = Assert.Single(pids);
    }

    [Fact]
    public async Task OpenDeferredAsync_AlternatingOrganizationsOnSinglePooledConnection_ReturnsOnlyOwnRows()
    {
        HashSet<int> pids = [];
        for (int i = 0; i < 8; i++)
        {
            OrganizationId organization = i % 2 == 0 ? _organizationA : _organizationB;
            OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_runtimeDataSource!, organization).ConfigureAwait(true);
            await using (db.ConfigureAwait(true))
            {
                _ = db.CreateFirstCommand(MemberProbe);
                List<Guid> ids = await ReadFirstIdsAsync(db).ConfigureAwait(true);
                Assert.Equal([organization.Value], ids);
                _ = pids.Add(await BackendPidAsync(db).ConfigureAwait(true));
            }
        }

        _ = Assert.Single(pids);
    }

    [Fact]
    public async Task OpenDeferredAsync_ConcurrentOrganizationsOnSinglePooledConnection_ReturnsOnlyOwnRows()
    {
        Task<bool>[] tasks = new Task<bool>[40];
        for (int i = 0; i < tasks.Length; i++)
        {
            OrganizationId organization = i % 2 == 0 ? _organizationA : _organizationB;
            tasks[i] = Task.Run(async () =>
            {
                OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_runtimeDataSource!, organization).ConfigureAwait(false);
                await using (db.ConfigureAwait(false))
                {
                    _ = db.CreateFirstCommand(MemberProbe);
                    List<Guid> ids = await ReadFirstIdsAsync(db).ConfigureAwait(false);
                    return ids.Count == 1 && ids[0] == organization.Value;
                }
            });
        }

        bool[] results = await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(60)).ConfigureAwait(true);

        Assert.All(results, Assert.True);
    }

    [Fact]
    public async Task DisposeAsync_AfterDeferredSession_LeavesPooledConnectionWithoutContext()
    {
        int sessionPid;
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_runtimeDataSource!, _organizationA).ConfigureAwait(true);
        await using (db.ConfigureAwait(true))
        {
            _ = db.CreateFirstCommand(MemberProbe);
            _ = await ReadFirstIdsAsync(db).ConfigureAwait(true);
            sessionPid = await BackendPidAsync(db).ConfigureAwait(true);
        }

        NpgsqlConnection conn = await _runtimeDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            Assert.Equal(sessionPid, conn.ProcessID);
            using NpgsqlCommand cmd = new("SELECT count(*) FROM member;", conn);
            _ = await Assert.ThrowsAsync<PostgresException>(cmd.ExecuteScalarAsync).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Connection_BeforeFirstCommandOnDeferredSession_ThrowsInvalidOperation()
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_runtimeDataSource!, _organizationA).ConfigureAwait(true);
        await using (db.ConfigureAwait(true))
        {
            _ = Assert.Throws<InvalidOperationException>(() => db.Connection);
            _ = Assert.Throws<InvalidOperationException>(() => db.Transaction);
        }
    }

    [Fact]
    public async Task ExecuteFirstReaderAsync_CallerCommandFails_LeavesSessionUnpinned()
    {
        OrganizationDbSession db = await OrganizationDbSession.OpenDeferredAsync(_runtimeDataSource!, _organizationA).ConfigureAwait(true);
        await using (db.ConfigureAwait(true))
        {
            _ = db.CreateFirstCommand("SELECT 1/0;");
            PostgresException ex = await Assert.ThrowsAsync<PostgresException>(() => db.ExecuteFirstReaderAsync()).ConfigureAwait(true);
            Assert.Equal("22012", ex.SqlState);
            _ = Assert.Throws<InvalidOperationException>(() => db.Connection);
        }

        OrganizationDbSession next = await OrganizationDbSession.OpenDeferredAsync(_runtimeDataSource!, _organizationB).ConfigureAwait(true);
        await using (next.ConfigureAwait(true))
        {
            _ = next.CreateFirstCommand(MemberProbe);
            Assert.Equal([_organizationB.Value], await ReadFirstIdsAsync(next).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task Batch_PinStatementFails_SecondCommandNeverExecutes()
    {
        NpgsqlConnection conn = await _runtimeDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            NpgsqlTransaction tx = await conn.BeginTransactionAsync().ConfigureAwait(true);
            await using (tx.ConfigureAwait(true))
            {
                NpgsqlBatch batch = new(conn, tx);
                await using (batch.ConfigureAwait(true))
                {
                    NpgsqlBatchCommand pin = new("SELECT set_config('nx.organization_id', $1::uuid::text, true);");
                    _ = pin.Parameters.AddWithValue("not-a-uuid");
                    batch.BatchCommands.Add(pin);
                    batch.BatchCommands.Add(new NpgsqlBatchCommand("SELECT nextval('nx_test_probe_seq');"));

                    PostgresException ex = await Assert.ThrowsAsync<PostgresException>(async () =>
                    {
                        NpgsqlDataReader reader = await batch.ExecuteReaderAsync().ConfigureAwait(true);
                        await reader.DisposeAsync().ConfigureAwait(true);
                    }).ConfigureAwait(true);
                    Assert.Equal("22P02", ex.SqlState);
                }
            }
        }

        NpgsqlConnection admin = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (admin.ConfigureAwait(true))
        {
            using NpgsqlCommand cmd = new("SELECT is_called FROM nx_test_probe_seq;", admin);
            object? isCalled = await cmd.ExecuteScalarAsync().ConfigureAwait(true);
            Assert.False((bool)isCalled!);
        }
    }

    [Fact]
    public async Task ExecuteFirstNonQueryAsync_SingleRowUpdate_ReturnsCallerCommandRowCount()
    {
        const string update = "UPDATE member SET display_name = display_name WHERE organization_id = $1;";

        OrganizationDbSession own = await OrganizationDbSession.OpenDeferredAsync(_runtimeDataSource!, _organizationA).ConfigureAwait(true);
        await using (own.ConfigureAwait(true))
        {
            NpgsqlBatchCommand c = own.CreateFirstCommand(update);
            _ = c.Parameters.AddWithValue(_organizationA.Value);
            Assert.Equal(1, await own.ExecuteFirstNonQueryAsync().ConfigureAwait(true));
        }

        OrganizationDbSession foreign = await OrganizationDbSession.OpenDeferredAsync(_runtimeDataSource!, _organizationA).ConfigureAwait(true);
        await using (foreign.ConfigureAwait(true))
        {
            NpgsqlBatchCommand c = foreign.CreateFirstCommand(update);
            _ = c.Parameters.AddWithValue(_organizationB.Value);
            Assert.Equal(0, await foreign.ExecuteFirstNonQueryAsync().ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task Create_AutoPrepareEnabled_PreparesRepeatedStatement()
        => Assert.True(await this.PreparedCountAfterRepeatsAsync(new PostgresDataSourceOptions { MaxAutoPrepare = 16, AutoPrepareMinUsages = 2 }).ConfigureAwait(true) >= 1);

    [Fact]
    public async Task Create_AutoPrepareDisabled_PreparesNothing()
        => Assert.Equal(0, await this.PreparedCountAfterRepeatsAsync(PostgresDataSourceOptions.Disabled).ConfigureAwait(true));

    private async Task<long> PreparedCountAfterRepeatsAsync(PostgresDataSourceOptions options)
    {
        NpgsqlDataSource ds = PostgresDataSourceFactory.Create(_postgres.GetConnectionString(), options);
        await using (ds.ConfigureAwait(true))
        {
            NpgsqlConnection conn = await ds.OpenConnectionAsync().ConfigureAwait(true);
            await using (conn.ConfigureAwait(true))
            {
                for (int i = 0; i < 4; i++)
                {
                    using NpgsqlCommand cmd = new("SELECT $1::int;", conn);
                    _ = cmd.Parameters.AddWithValue(i);
                    _ = await cmd.ExecuteScalarAsync().ConfigureAwait(true);
                }

                using NpgsqlCommand count = new("SELECT count(*) FROM pg_prepared_statements;", conn);
                return (long)(await count.ExecuteScalarAsync().ConfigureAwait(true))!;
            }
        }
    }

    private static async Task<List<Guid>> ReadIdsAsync(NpgsqlCommand cmd)
    {
        List<Guid> ids = [];
        NpgsqlDataReader reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                ids.Add(reader.GetGuid(0));
            }
        }

        return ids;
    }

    private static async Task<List<Guid>> ReadFirstIdsAsync(OrganizationDbSession db)
    {
        List<Guid> ids = [];
        NpgsqlDataReader reader = await db.ExecuteFirstReaderAsync().ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync().ConfigureAwait(false))
            {
                ids.Add(reader.GetGuid(0));
            }
        }

        return ids;
    }

    private static async Task<int> BackendPidAsync(OrganizationDbSession db)
    {
        using NpgsqlCommand cmd = new("SELECT pg_backend_pid();", db.Connection, db.Transaction);
        return (int)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
    }

    private static async Task SeedActiveMemberAsync(
        PostgresIdentityStores identityStore,
        OrganizationId organizationId,
        string slug,
        MemberId memberId,
        string displayName,
        DateTimeOffset now)
    {
        await identityStore.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organizationId,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = now,
        }).ConfigureAwait(false);

        IReadOnlyList<OrganizationRoleDefinition> systemRoles = SystemRoleCatalog.CreateSystemRoles(organizationId, now);
        await identityStore.Roles.EnsureSystemRolesSeededAsync(organizationId, systemRoles).ConfigureAwait(false);
        RoleId memberRoleId = systemRoles.First(static r => string.Equals(r.Slug, SystemRoleCatalog.MemberSlug, StringComparison.Ordinal)).Id;

        await identityStore.Credentials.CreateProvisionedMemberAsync(
            organizationId,
            new MemberRecord
            {
                OrganizationId = organizationId,
                Id = memberId,
                DisplayName = displayName,
                EmailNormalized = $"{memberId.Value:N}@nx.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "test-hash",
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
