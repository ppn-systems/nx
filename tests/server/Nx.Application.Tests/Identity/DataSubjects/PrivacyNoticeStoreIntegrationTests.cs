// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Identity.Audit;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Audit;
using Nx.Domain.Identity.DataSubjects;
using Nx.Domain.Identity.Members;
using Nx.Domain.Identity.Organizations;
using Nx.Domain.Identity.Roles;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests.Identity.DataSubjects;

[Trait("Category", "Integration")]
public sealed class PrivacyNoticeStoreIntegrationTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 17, 12, 0, 0, TimeSpan.Zero);

    private readonly PostgresTestDatabase _postgres = new();

    private NpgsqlDataSource? _adminDataSource;
    private NpgsqlDataSource? _runtimeDataSource;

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
                """,
                conn);
            _ = await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        NpgsqlConnectionStringBuilder runtimeBuilder = new(adminConnStr)
        {
            Username = "nx_runtime",
            Password = "nx_runtime_test",
        };
        _runtimeDataSource = PostgresDataSourceFactory.Create(runtimeBuilder.ConnectionString);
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
    public async Task Acknowledge_InsertsRow_AndLatestReturnsHighestVersion()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId member) = await this.SeedAsync("pn-latest").ConfigureAwait(true);

        Assert.True(await store.PrivacyNotices.AcknowledgeAsync(organization, member, 1, s_now).ConfigureAwait(true));
        Assert.True(await store.PrivacyNotices.AcknowledgeAsync(organization, member, 2, s_now.AddDays(1)).ConfigureAwait(true));

        PrivacyAckRecord? latest = await store.PrivacyNotices.GetLatestAsync(organization, member).ConfigureAwait(true);

        Assert.NotNull(latest);
        Assert.Equal(2, latest.Version);
        Assert.Equal(s_now.AddDays(1), latest.AcknowledgedAt);
    }

    [Fact]
    public async Task Acknowledge_SameVersionTwice_InsertsOnce()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId member) = await this.SeedAsync("pn-twice").ConfigureAwait(true);

        Assert.True(await store.PrivacyNotices.AcknowledgeAsync(organization, member, 1, s_now).ConfigureAwait(true));
        Assert.False(await store.PrivacyNotices.AcknowledgeAsync(organization, member, 1, s_now.AddHours(5)).ConfigureAwait(true));

        PrivacyAckRecord? latest = await store.PrivacyNotices.GetLatestAsync(organization, member).ConfigureAwait(true);
        Assert.Equal(s_now, latest!.AcknowledgedAt);
    }

    [Fact]
    public async Task UpdateAndDelete_ByRuntimeRole_FailWith42501()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId member) = await this.SeedAsync("pn-immutable").ConfigureAwait(true);
        _ = await store.PrivacyNotices.AcknowledgeAsync(organization, member, 1, s_now).ConfigureAwait(true);

        NpgsqlConnection conn = await _runtimeDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand update = new("UPDATE member_privacy_ack SET notice_version = 9;", conn);
            PostgresException updateEx = await Assert.ThrowsAsync<PostgresException>(update.ExecuteNonQueryAsync).ConfigureAwait(true);
            Assert.Equal("42501", updateEx.SqlState);

            using NpgsqlCommand delete = new("DELETE FROM member_privacy_ack;", conn);
            PostgresException deleteEx = await Assert.ThrowsAsync<PostgresException>(delete.ExecuteNonQueryAsync).ConfigureAwait(true);
            Assert.Equal("42501", deleteEx.SqlState);
        }
    }

    [Fact]
    public async Task CrossOrganization_OrganizationBSession_CannotReadOrInsertOrganizationARow()
    {
        (PostgresIdentityStores store, OrganizationId organizationA, MemberId memberA) = await this.SeedAsync("pn-iso-a").ConfigureAwait(true);
        _ = await store.PrivacyNotices.AcknowledgeAsync(organizationA, memberA, 1, s_now).ConfigureAwait(true);
        (_, OrganizationId organizationB, _) = await this.SeedAsync("pn-iso-b").ConfigureAwait(true);

        // Reading organization A's member through organization B's tenant context returns nothing.
        Assert.Null(await store.PrivacyNotices.GetLatestAsync(organizationB, memberA).ConfigureAwait(true));

        // A session pinned to organization B cannot insert a row that claims organization A.
        OrganizationDbSession db = await OrganizationDbSession.OpenAsync(_runtimeDataSource!, organizationB).ConfigureAwait(true);
        await using (db.ConfigureAwait(true))
        {
            using NpgsqlCommand insert = new(PrivacyNoticeSql.InsertPrivacyAck, db.Connection, db.Transaction);
            _ = insert.Parameters.AddWithValue(organizationA.Value);
            _ = insert.Parameters.AddWithValue(memberA.Value);
            _ = insert.Parameters.AddWithValue(7);
            _ = insert.Parameters.AddWithValue(s_now.UtcDateTime);
            PostgresException ex = await Assert.ThrowsAsync<PostgresException>(insert.ExecuteNonQueryAsync).ConfigureAwait(true);
            Assert.Equal("42501", ex.SqlState);
        }
    }

    [Fact]
    public async Task NoOrganizationContext_ReadsNothing()
    {
        (PostgresIdentityStores store, OrganizationId organization, MemberId member) = await this.SeedAsync("pn-noctx").ConfigureAwait(true);
        _ = await store.PrivacyNotices.AcknowledgeAsync(organization, member, 1, s_now).ConfigureAwait(true);

        NpgsqlConnection conn = await _runtimeDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand count = new("SELECT count(*) FROM member_privacy_ack;", conn);
            object? result = await count.ExecuteScalarAsync().ConfigureAwait(true);
            Assert.Equal(0L, result);
        }
    }

    private async Task<(PostgresIdentityStores Store, OrganizationId Organization, MemberId Member)> SeedAsync(string slug)
    {
        PostgresIdentityStores store = new(_runtimeDataSource!);
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId member = MemberId.NewVersion7();

        await store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = organization,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(true);

        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(organization, s_now);
        await store.Roles.EnsureSystemRolesSeededAsync(organization, roles).ConfigureAwait(true);

        await store.Credentials.CreateProvisionedMemberAsync(
            organization,
            new MemberRecord
            {
                OrganizationId = organization,
                Id = member,
                DisplayName = "Member",
                EmailNormalized = $"{slug}@x.vn",
                Role = OrganizationRole.Member,
                Status = MemberStatus.Active,
                PasswordHash = "hash",
                CreatedAt = s_now,
            },
            [new MemberRoleAssignment(roles[2].Id, null)],
            new AuditLogEntry
            {
                OrganizationId = organization,
                Id = Guid.CreateVersion7(s_now),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = s_now,
            }).ConfigureAwait(true);

        return (store, organization, member);
    }
}
