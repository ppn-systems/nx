// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Identity.Roles;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Infrastructure.Persistence.Identity.Organizations;
using Nx.Infrastructure.Persistence.Storage;
using Nx.Server.TestDoubles;
using Nx.Server.TestDoubles.Seeding;
using Xunit;

namespace Nx.Application.Tests.Storage;

[Trait("Category", "Integration")]
public sealed class PostgresStoragePendingSweepIntegrationTests : IAsyncLifetime
{
    // NX_TEST_POSTGRES_ADMIN_CONNECTION (existing server instead of a container) is honoured by PostgresTestCluster.
    private readonly PostgresTestDatabase _postgres = new();

    private PostgresStorageObjectDeletionQueue? _store;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync().ConfigureAwait(false);

        _store = new PostgresStorageObjectDeletionQueue(_postgres.Runtime);
    }

    public async Task DisposeAsync() => await _postgres.DisposeAsync().ConfigureAwait(false);

    [Fact]
    public async Task ListExpired_ReturnsOnlyOwnOrganizationPendingOlderThanCutoff()
    {
        (OrganizationId organizationA, MemberId memberA) = await this.SeedOrganizationAsync("list-a").ConfigureAwait(true);
        (OrganizationId organizationB, MemberId memberB) = await this.SeedOrganizationAsync("list-b").ConfigureAwait(true);
        Guid oldPending = await this.InsertAsync(organizationA, memberA, status: 1, ageHours: 3).ConfigureAwait(true);
        _ = await this.InsertAsync(organizationA, memberA, status: 1, ageHours: 0).ConfigureAwait(true);
        _ = await this.InsertAsync(organizationA, memberA, status: 2, ageHours: 5).ConfigureAwait(true);
        _ = await this.InsertAsync(organizationB, memberB, status: 1, ageHours: 4).ConfigureAwait(true);

        IReadOnlyList<PendingObjectRef> listed = await _store!
            .ListExpiredPendingObjectsAsync(organizationA, DateTimeOffset.UtcNow.AddHours(-1), 100).ConfigureAwait(true);

        PendingObjectRef only = Assert.Single(listed);
        Assert.Equal(oldPending, only.Id.Value);
        Assert.Equal($"{organizationA.Value:N}/attachments/{oldPending:N}", only.ObjectKey);
    }

    [Fact]
    public async Task DeletePending_DoesNotDeleteCommittedOrOtherOrganization()
    {
        (OrganizationId organizationA, MemberId memberA) = await this.SeedOrganizationAsync("del-a").ConfigureAwait(true);
        (OrganizationId organizationB, MemberId memberB) = await this.SeedOrganizationAsync("del-b").ConfigureAwait(true);
        Guid pendingA = await this.InsertAsync(organizationA, memberA, status: 1, ageHours: 3).ConfigureAwait(true);
        Guid committedA = await this.InsertAsync(organizationA, memberA, status: 2, ageHours: 3).ConfigureAwait(true);
        Guid pendingB = await this.InsertAsync(organizationB, memberB, status: 1, ageHours: 3).ConfigureAwait(true);
        Guid youngA = await this.InsertAsync(organizationA, memberA, status: 1, ageHours: 0).ConfigureAwait(true);
        DateTimeOffset cutoff = DateTimeOffset.UtcNow.AddHours(-1);

        Assert.Empty(await _store!.DeleteExpiredPendingObjectsAsync(organizationA, [new StorageObjectId(committedA)], cutoff).ConfigureAwait(true));
        Assert.Empty(await _store.DeleteExpiredPendingObjectsAsync(organizationA, [new StorageObjectId(pendingB)], cutoff).ConfigureAwait(true));
        Assert.Empty(await _store.DeleteExpiredPendingObjectsAsync(organizationA, [new StorageObjectId(youngA)], cutoff).ConfigureAwait(true));
        Assert.Equal([new StorageObjectId(pendingA)], await _store.DeleteExpiredPendingObjectsAsync(organizationA, [new StorageObjectId(pendingA)], cutoff).ConfigureAwait(true));

        Assert.Equal(1, await this.CountAsync(organizationA, committedA).ConfigureAwait(true));
        Assert.Equal(1, await this.CountAsync(organizationB, pendingB).ConfigureAwait(true));
        Assert.Equal(0, await this.CountAsync(organizationA, pendingA).ConfigureAwait(true));
    }

    [Fact]
    public async Task DeletePending_BatchOfMixedRows_RemovesOnlyPendingExpiredOfTheOrganization()
    {
        (OrganizationId organizationA, MemberId memberA) = await this.SeedOrganizationAsync("batch-a").ConfigureAwait(true);
        (OrganizationId organizationB, MemberId memberB) = await this.SeedOrganizationAsync("batch-b").ConfigureAwait(true);
        Guid pendingA = await this.InsertAsync(organizationA, memberA, status: 1, ageHours: 3).ConfigureAwait(true);
        Guid committedA = await this.InsertAsync(organizationA, memberA, status: 2, ageHours: 3).ConfigureAwait(true);
        Guid pendingB = await this.InsertAsync(organizationB, memberB, status: 1, ageHours: 3).ConfigureAwait(true);
        Guid youngA = await this.InsertAsync(organizationA, memberA, status: 1, ageHours: 0).ConfigureAwait(true);
        DateTimeOffset cutoff = DateTimeOffset.UtcNow.AddHours(-1);

        IReadOnlyList<StorageObjectId> removed = await _store!.DeleteExpiredPendingObjectsAsync(
            organizationA,
            [new StorageObjectId(pendingA), new StorageObjectId(committedA), new StorageObjectId(pendingB), new StorageObjectId(youngA)],
            cutoff).ConfigureAwait(true);

        Assert.Equal([new StorageObjectId(pendingA)], removed);
        Assert.Equal(0, await this.CountAsync(organizationA, pendingA).ConfigureAwait(true));
        Assert.Equal(1, await this.CountAsync(organizationA, committedA).ConfigureAwait(true));
        Assert.Equal(1, await this.CountAsync(organizationB, pendingB).ConfigureAwait(true));
        Assert.Equal(1, await this.CountAsync(organizationA, youngA).ConfigureAwait(true));
    }

    [Fact]
    public async Task CompleteDeletions_RemovesOnlyPendingDeleteRowsOfTheOrganization()
    {
        (OrganizationId organizationA, MemberId memberA) = await this.SeedOrganizationAsync("done-a").ConfigureAwait(true);
        (OrganizationId organizationB, MemberId memberB) = await this.SeedOrganizationAsync("done-b").ConfigureAwait(true);
        Guid queuedA = await this.InsertAsync(organizationA, memberA, status: 3, ageHours: 3).ConfigureAwait(true);
        Guid committedA = await this.InsertAsync(organizationA, memberA, status: 2, ageHours: 3).ConfigureAwait(true);
        Guid queuedB = await this.InsertAsync(organizationB, memberB, status: 3, ageHours: 3).ConfigureAwait(true);

        int completed = await _store!.CompleteObjectDeletionsAsync(
            organizationA,
            [new StorageObjectId(queuedA), new StorageObjectId(committedA), new StorageObjectId(queuedB)]).ConfigureAwait(true);

        Assert.Equal(1, completed);
        Assert.Equal(0, await this.CountAsync(organizationA, queuedA).ConfigureAwait(true));
        Assert.Equal(1, await this.CountAsync(organizationA, committedA).ConfigureAwait(true));
        Assert.Equal(1, await this.CountAsync(organizationB, queuedB).ConfigureAwait(true));
    }

    [Fact]
    public async Task AbandonedStaffUploads_AreQueuedAndListedForTheirOwnOrganizationOnly()
    {
        (OrganizationId organizationA, MemberId memberA) = await this.SeedOrganizationAsync("staff-a").ConfigureAwait(true);
        (OrganizationId organizationB, MemberId memberB) = await this.SeedOrganizationAsync("staff-b").ConfigureAwait(true);
        Guid pendingA = await this.InsertAsync(organizationA, memberA, status: 1, ageHours: 3, purpose: 8).ConfigureAwait(true);
        Guid pendingB = await this.InsertAsync(organizationB, memberB, status: 1, ageHours: 4, purpose: 8).ConfigureAwait(true);
        Guid queuedB = await this.InsertAsync(organizationB, memberB, status: 3, ageHours: 4, purpose: 8).ConfigureAwait(true);
        DateTimeOffset now = DateTimeOffset.UtcNow;

        // As the owner of the tables, whom row-level security does not hold back: only the statements' own predicates do.
        PostgresStorageObjectDeletionQueue store = new(_postgres.Admin);
        await store.QueueAbandonedStaffUploadsAsync(organizationA, now.AddHours(-1), now, 100).ConfigureAwait(true);
        IReadOnlyList<PendingObjectRef> listed = await store.ListAbandonedStaffDeletionsAsync(organizationA, 100).ConfigureAwait(true);

        Assert.Equal(pendingA, Assert.Single(listed).Id.Value);
        Assert.Equal(3, await this.StatusAsync(pendingA).ConfigureAwait(true));
        Assert.Equal(1, await this.StatusAsync(pendingB).ConfigureAwait(true));
        Assert.Equal(queuedB, Assert.Single(await store.ListAbandonedStaffDeletionsAsync(organizationB, 100).ConfigureAwait(true)).Id.Value);
    }

    [Fact]
    public async Task ListOrganizationIds_ReturnsAllOrganizations()
    {
        (OrganizationId organizationA, _) = await this.SeedOrganizationAsync("ids-a").ConfigureAwait(true);
        (OrganizationId organizationB, _) = await this.SeedOrganizationAsync("ids-b").ConfigureAwait(true);

        IReadOnlyList<OrganizationId> ids = await new PostgresOrganizationDirectory(_postgres.Runtime).ListOrganizationIdsAsync().ConfigureAwait(true);

        Assert.Contains(organizationA, ids);
        Assert.Contains(organizationB, ids);
    }

    private async Task<(OrganizationId Organization, MemberId Member)> SeedOrganizationAsync(string slug)
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        MemberId member = MemberId.NewVersion7();
        await PostgresSeed.OrganizationAsync(_postgres.Admin, organization.Value, $"{slug}-{organization.Value:N}", $"Organization {slug}").ConfigureAwait(false);
        await PostgresSeed.MemberAsync(_postgres.Admin, organization.Value, member.Value, "Member", OrganizationRole.Guest, MemberStatus.Invited).ConfigureAwait(false);
        return (organization, member);
    }

    private async Task<Guid> InsertAsync(OrganizationId organization, MemberId member, short status, int ageHours, short purpose = 4)
    {
        Guid id = Guid.CreateVersion7();
        await _postgres.ExecAsync(
            $"""
            INSERT INTO storage_object (organization_id, id, uploader_id, purpose, object_key, original_file_name, content_type, size_bytes, status, created_at)
            VALUES ('{organization.Value}', '{id}', '{member.Value}', {purpose}, '{organization.Value:N}/attachments/{id:N}', 'f.bin', 'application/octet-stream', 5, {status}, now() - interval '{ageHours} hours');
            """).ConfigureAwait(false);
        return id;
    }

    private async Task<int> StatusAsync(Guid id)
    {
        NpgsqlConnection conn = await _postgres.Admin.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new($"SELECT status::int FROM storage_object WHERE id = '{id}';", conn);
            return (int)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }

    private async Task<long> CountAsync(OrganizationId organization, Guid id)
    {
        NpgsqlConnection conn = await _postgres.Admin.OpenConnectionAsync().ConfigureAwait(false);
        await using (conn.ConfigureAwait(false))
        {
            using NpgsqlCommand cmd = new($"SELECT count(*) FROM storage_object WHERE organization_id = '{organization.Value}' AND id = '{id}';", conn);
            return (long)(await cmd.ExecuteScalarAsync().ConfigureAwait(false))!;
        }
    }
}
