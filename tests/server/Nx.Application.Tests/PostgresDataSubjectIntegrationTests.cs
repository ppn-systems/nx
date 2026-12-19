// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Identity;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity;
using Nx.Infrastructure.Migrations;
using Nx.Infrastructure.Persistence;
using Nx.Infrastructure.Persistence.DataSubjects;
using Nx.Infrastructure.Persistence.Identity;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

[Trait("Category", "Integration")]
public sealed class PostgresDataSubjectIntegrationTests : IAsyncLifetime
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
    public async Task Migration_IsIdempotent_AndForcesRls()
    {
        await SqlMigrationRunner.MigrateAsync(_adminDataSource!).ConfigureAwait(true);

        NpgsqlConnection conn = await _adminDataSource!.OpenConnectionAsync().ConfigureAwait(true);
        await using (conn.ConfigureAwait(true))
        {
            using NpgsqlCommand cmd = new("SELECT relforcerowsecurity FROM pg_class WHERE relname = 'data_subject_request';", conn);
            Assert.Equal(true, await cmd.ExecuteScalarAsync().ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task Insert_IsIdempotentPerActiveRequest_ListsNewestFirst_AndClaimsWithLease()
    {
        (PostgresIdentityStores store, OrganizationId org, MemberId member) = await this.SeedAsync("ds-flow").ConfigureAwait(true);
        PostgresDataSubjectStore ds = store.DataSubjects;

        DataSubjectRequest first = NewRequest(org, member, DataSubjectRequestKind.Export, s_now);
        (Guid id1, bool created1) = await ds.InsertAsync(first, null).ConfigureAwait(true);
        (Guid id2, bool created2) = await ds.InsertAsync(NewRequest(org, member, DataSubjectRequestKind.Export, s_now), null).ConfigureAwait(true);
        _ = await ds.InsertAsync(NewRequest(org, member, DataSubjectRequestKind.MemberErasure, s_now.AddMinutes(1)), null).ConfigureAwait(true);

        Assert.True(created1);
        Assert.False(created2);
        Assert.Equal(id1, id2);

        IReadOnlyList<DataSubjectRequest> list = await ds.ListAsync(org, 10, Guid.Empty).ConfigureAwait(true);
        Assert.Equal(2, list.Count);
        Assert.Equal(DataSubjectRequestKind.MemberErasure, list[0].Kind);
        IReadOnlyList<DataSubjectRequest> older = await ds.ListAsync(org, 10, list[0].Id).ConfigureAwait(true);
        Assert.Equal(id1, Assert.Single(older).Id);

        DataSubjectRequest? claimed = await ds.ClaimNextAsync(org, s_now.AddMinutes(2), s_now.AddMinutes(12)).ConfigureAwait(true);
        Assert.NotNull(claimed);
        Assert.Equal(DataSubjectRequestStatus.Running, claimed.Status);
        Assert.Equal(1, claimed.Attempts);

        // Lease not yet expired: the other request is claimable, this one is not.
        DataSubjectRequest? second = await ds.ClaimNextAsync(org, s_now.AddMinutes(3), s_now.AddMinutes(13)).ConfigureAwait(true);
        Assert.NotNull(second);
        Assert.NotEqual(claimed.Id, second.Id);
        Assert.Null(await ds.ClaimNextAsync(org, s_now.AddMinutes(4), s_now.AddMinutes(14)).ConfigureAwait(true));

        // Expired lease is reclaimed.
        DataSubjectRequest? reclaimed = await ds.ClaimNextAsync(org, s_now.AddMinutes(30), s_now.AddMinutes(40)).ConfigureAwait(true);
        Assert.NotNull(reclaimed);
        Assert.Equal(2, reclaimed.Attempts);

        AuditLogEntry audit = AuditLogEntry.Create(org, member, AuditAction.DataSubjectExportGenerated, s_now, targetMemberId: member, targetKind: AuditTargetKind.DataSubjectRequest, targetId: reclaimed.Id);
        bool changed = await ds.SaveAsync(reclaimed with { Status = DataSubjectRequestStatus.Completed, CompletedAt = s_now, LockedUntil = null }, audit).ConfigureAwait(true);
        bool again = await ds.SaveAsync(reclaimed with { Status = DataSubjectRequestStatus.Completed, CompletedAt = s_now, LockedUntil = null }, audit).ConfigureAwait(true);
        Assert.True(changed);
        Assert.False(again);
        DataSubjectRequest? stored = await ds.GetAsync(org, reclaimed.Id).ConfigureAwait(true);
        Assert.Equal(DataSubjectRequestStatus.Completed, stored!.Status);
    }

    [Fact]
    public async Task SubjectState_LegalHold_AndErasedFlags_AreReadPerOrganization()
    {
        (PostgresIdentityStores store, OrganizationId org, MemberId member) = await this.SeedAsync("ds-state").ConfigureAwait(true);
        PostgresDataSubjectStore ds = store.DataSubjects;

        DataSubjectSubjectState state = await ds.GetMemberStateAsync(org, member, s_now).ConfigureAwait(true);
        DataSubjectSubjectState missing = await ds.GetMemberStateAsync(org, MemberId.NewVersion7(), s_now).ConfigureAwait(true);

        Assert.True(state.Exists);
        Assert.False(state.Erased);
        Assert.False(missing.Exists);
        Assert.False(await ds.IsOrganizationOnLegalHoldAsync(org).ConfigureAwait(true));
        Assert.False(await ds.IsMemberErasedAsync(org, member).ConfigureAwait(true));
        Assert.False((await ds.GetContactStateAsync(org, Guid.NewGuid()).ConfigureAwait(true)).Exists);
    }

    [Fact]
    public async Task CrossOrganization_CreateListGet_AreInvisible()
    {
        (PostgresIdentityStores store, OrganizationId orgA, MemberId memberA) = await this.SeedAsync("ds-iso-a").ConfigureAwait(true);
        (_, OrganizationId orgB, MemberId memberB) = await this.SeedAsync("ds-iso-b").ConfigureAwait(true);
        PostgresDataSubjectStore ds = store.DataSubjects;
        (Guid idA, _) = await ds.InsertAsync(NewRequest(orgA, memberA, DataSubjectRequestKind.Export, s_now), null).ConfigureAwait(true);

        Assert.Empty(await ds.ListAsync(orgB, 10, Guid.Empty).ConfigureAwait(true));
        Assert.Null(await ds.GetAsync(orgB, idA).ConfigureAwait(true));
        Assert.False((await ds.GetMemberStateAsync(orgB, memberA, s_now).ConfigureAwait(true)).Exists);
        Assert.Null(await ds.ClaimNextAsync(orgB, s_now.AddDays(1), s_now.AddDays(2)).ConfigureAwait(true));
        Assert.True((await ds.GetMemberStateAsync(orgB, memberB, s_now).ConfigureAwait(true)).Exists);
    }

    private static DataSubjectRequest NewRequest(OrganizationId org, MemberId subject, DataSubjectRequestKind kind, DateTimeOffset requestedAt)
        => new()
        {
            OrganizationId = org,
            Id = Guid.CreateVersion7(requestedAt),
            Kind = kind,
            SubjectMemberId = subject,
            Status = DataSubjectRequestStatus.Queued,
            RequestedBy = subject,
            RequestedAt = requestedAt,
            DueAt = requestedAt.AddDays(15),
            NextAttemptAt = requestedAt,
        };

    private async Task<(PostgresIdentityStores Store, OrganizationId Org, MemberId Member)> SeedAsync(string slug)
    {
        PostgresIdentityStores store = new(_runtimeDataSource!);
        OrganizationId org = OrganizationId.NewVersion7();
        MemberId member = MemberId.NewVersion7();

        await store.Organizations.UpsertOrganizationAsync(new OrganizationRecord
        {
            Id = org,
            Slug = slug,
            Name = slug,
            Status = OrganizationStatus.Active,
            CreatedAt = s_now,
        }).ConfigureAwait(true);

        IReadOnlyList<OrganizationRoleDefinition> roles = SystemRoleCatalog.CreateSystemRoles(org, s_now);
        await store.Roles.EnsureSystemRolesSeededAsync(org, roles).ConfigureAwait(true);

        await store.Credentials.CreateProvisionedMemberAsync(
            org,
            new MemberRecord
            {
                OrganizationId = org,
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
                OrganizationId = org,
                Id = Guid.CreateVersion7(s_now),
                ActorMemberId = member,
                TargetMemberId = member,
                Action = AuditAction.MemberProvisioned,
                CreatedAt = s_now,
            }).ConfigureAwait(true);

        return (store, org, member);
    }
}
