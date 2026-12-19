// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Xunit;

namespace Nx.Application.Tests;

[Trait("Category", "Integration")]
public sealed class PostgresStoragePendingSweepIntegrationTests : IAsyncLifetime
{
    private const string ExternalConnectionVariable = "NX_TEST_POSTGRES_ADMIN_CONNECTION";

    private readonly PostgreSqlContainer? _postgres = Environment.GetEnvironmentVariable(ExternalConnectionVariable) is null
        ? new PostgreSqlBuilder().WithImage("postgres:17-alpine").Build()
        : null;

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;
    private PostgresStorageObjectStore? _store;

    public async Task InitializeAsync()
    {
        string adminConnStr;
        if (_postgres is not null)
        {
            await _postgres.StartAsync().ConfigureAwait(false);
            adminConnStr = _postgres.GetConnectionString();
        }
        else
        {
            adminConnStr = Environment.GetEnvironmentVariable(ExternalConnectionVariable)!;
        }

        _adminDataSource = PostgresDataSourceFactory.Create(adminConnStr);
        await SqlMigrationRunner.MigrateAsync(_adminDataSource).ConfigureAwait(false);

        await this.ExecAsync(
            """
            DO $$
            BEGIN
                IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'nx_runtime') THEN
                    CREATE USER nx_runtime WITH PASSWORD 'nx_runtime_test' NOSUPERUSER NOBYPASSRLS IN ROLE nx_app;
                END IF;
            END
            $$;
            """).ConfigureAwait(false);

        NpgsqlConnectionStringBuilder runtimeBuilder = new(adminConnStr)
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
        _store = new PostgresStorageObjectStore(_runtimeDataSource);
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

        if (_postgres is not null)
        {
            await _postgres.DisposeAsync().ConfigureAwait(false);
        }
    }

    [Fact]
    public async Task ListExpired_ReturnsOnlyOwnOrgPendingOlderThanCutoff()
    {
        (OrganizationId orgA, MemberId memberA) = await this.SeedOrganizationAsync("list-a").ConfigureAwait(true);
        (OrganizationId orgB, MemberId memberB) = await this.SeedOrganizationAsync("list-b").ConfigureAwait(true);
        Guid oldPending = await this.InsertAsync(orgA, memberA, status: 1, ageHours: 3).ConfigureAwait(true);
        _ = await this.InsertAsync(orgA, memberA, status: 1, ageHours: 0).ConfigureAwait(true);
        _ = await this.InsertAsync(orgA, memberA, status: 2, ageHours: 5).ConfigureAwait(true);
        _ = await this.InsertAsync(orgB, memberB, status: 1, ageHours: 4).ConfigureAwait(true);

        IReadOnlyList<PendingObjectRef> listed = await _store!
            .ListExpiredPendingObjectsAsync(orgA, DateTimeOffset.UtcNow.AddHours(-1), 100).ConfigureAwait(true);

        PendingObjectRef only = Assert.Single(listed);
        Assert.Equal(oldPending, only.Id.Value);
        Assert.Equal($"{orgA.Value:N}/attachments/{oldPending:N}", only.ObjectKey);
    }

    [Fact]
    public async Task DeletePending_DoesNotDeleteCommittedOrOtherOrg()
    {
        (OrganizationId orgA, MemberId memberA) = await this.SeedOrganizationAsync("del-a").ConfigureAwait(true);
        (OrganizationId orgB, MemberId memberB) = await this.SeedOrganizationAsync("del-b").ConfigureAwait(true);
        Guid pendingA = await this.InsertAsync(orgA, memberA, status: 1, ageHours: 3).ConfigureAwait(true);
        Guid committedA = await this.InsertAsync(orgA, memberA, status: 2, ageHours: 3).ConfigureAwait(true);
        Guid pendingB = await this.InsertAsync(orgB, memberB, status: 1, ageHours: 3).ConfigureAwait(true);
        Guid youngA = await this.InsertAsync(orgA, memberA, status: 1, ageHours: 0).ConfigureAwait(true);
        DateTimeOffset cutoff = DateTimeOffset.UtcNow.AddHours(-1);

        Assert.False(await _store!.DeleteExpiredPendingObjectAsync(orgA, new StorageObjectId(committedA), cutoff).ConfigureAwait(true));
        Assert.False(await _store.DeleteExpiredPendingObjectAsync(orgA, new StorageObjectId(pendingB), cutoff).ConfigureAwait(true));
        Assert.False(await _store.DeleteExpiredPendingObjectAsync(orgA, new StorageObjectId(youngA), cutoff).ConfigureAwait(true));
        Assert.True(await _store.DeleteExpiredPendingObjectAsync(orgA, new StorageObjectId(pendingA), cutoff).ConfigureAwait(true));

        Assert.Equal(1, await this.CountAsync(orgA, committedA).ConfigureAwait(true));
        Assert.Equal(1, await this.CountAsync(orgB, pendingB).ConfigureAwait(true));
        Assert.Equal(0, await this.CountAsync(orgA, pendingA).ConfigureAwait(true));
    }

    [Fact]
    public async Task ListOrganizationIds_ReturnsAllOrganizations()
    {
        (OrganizationId orgA, _) = await this.SeedOrganizationAsync("ids-a").ConfigureAwait(true);
        (OrganizationId orgB, _) = await this.SeedOrganizationAsync("ids-b").ConfigureAwait(true);

        IReadOnlyList<OrganizationId> ids = await _store!.ListOrganizationIdsAsync().ConfigureAwait(true);

        Assert.Contains(orgA, ids);
        Assert.Contains(orgB, ids);
    }

    private async Task<(OrganizationId Org, MemberId Member)> SeedOrganizationAsync(string slug)
    {
        OrganizationId org = OrganizationId.NewVersion7();
        MemberId member = MemberId.NewVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO organization (id, slug, name, status) VALUES ('{org.Value}', '{slug}-{org.Value:N}', 'Org {slug}', 1);
            INSERT INTO member (organization_id, id, display_name, organization_role, status) VALUES ('{org.Value}', '{member.Value}', 'Member', 1, 1);
            """).ConfigureAwait(false);
        return (org, member);
    }

    private async Task<Guid> InsertAsync(OrganizationId org, MemberId member, short status, int ageHours)
    {
        Guid id = Guid.CreateVersion7();
        await this.ExecAsync(
            $"""
            INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at)
            VALUES ('{org.Value}', '{id}', '{member.Value}', 4, '{org.Value:N}/attachments/{id:N}', 'f.bin', 'application/octet-stream', 5, {status}, now() - interval '{ageHours} hours');
            """).ConfigureAwait(false);
        return id;
    }

    private async Task<long> CountAsync(OrganizationId org, Guid id)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new($"SELECT count(*) FROM storage_object WHERE organization_id = '{org.Value}' AND id = '{id}';", conn);
            return (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    private async Task ExecAsync(string sql)
    {
        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new(sql, conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
    }
}
