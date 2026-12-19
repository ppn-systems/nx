// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Application.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Application.Tests;

public sealed class StoragePendingObjectSweeperTests
{
    private static readonly TimeSpan s_retention = TimeSpan.FromHours(1);

    private readonly InMemoryStorageObjectStore _store = new();
    private readonly FakeStoredObjectInspector _inspector = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));

    private StoragePendingObjectSweeper Create()
        => new(_store, _inspector, _time, TimeSpan.FromMinutes(10), s_retention, 100, NullLogger.Instance);

    private async Task<StorageObjectRecord> SeedAsync(OrganizationId org, TimeSpan age, StorageObjectStatus status = StorageObjectStatus.Pending)
    {
        StorageObjectId id = StorageObjectId.NewVersion7();
        StorageObjectRecord record = new()
        {
            OrganizationId = org,
            Id = id,
            UploaderId = MemberId.NewVersion7(),
            Purpose = Nx.Contracts.Storage.StorageObjectPurpose.ChatAttachment,
            ObjectKey = $"{org.Value:N}/attachments/{id.Value:N}",
            OriginalFileName = "f.bin",
            ContentType = "application/octet-stream",
            SizeBytes = 5,
            Status = status,
            CreatedAt = _time.GetUtcNow() - age,
        };
        await _store.CreatePendingObjectAsync(org, record).ConfigureAwait(false);
        return record;
    }

    [Fact]
    public async Task Sweep_DeletesObjectThenRow_ForExpiredPending()
    {
        OrganizationId org = OrganizationId.NewVersion7();
        StorageObjectRecord old = await this.SeedAsync(org, TimeSpan.FromHours(2)).ConfigureAwait(true);

        await this.Create().SweepAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal([old.ObjectKey], _inspector.DeletedKeys);
        Assert.Null(await _store.GetObjectAsync(org, old.Id).ConfigureAwait(true));
    }

    [Fact]
    public async Task Sweep_KeepsPendingYoungerThanRetention()
    {
        OrganizationId org = OrganizationId.NewVersion7();
        StorageObjectRecord young = await this.SeedAsync(org, TimeSpan.FromMinutes(30)).ConfigureAwait(true);

        await this.Create().SweepAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Empty(_inspector.DeletedKeys);
        Assert.NotNull(await _store.GetObjectAsync(org, young.Id).ConfigureAwait(true));
    }

    [Fact]
    public async Task Sweep_KeepsCommitted()
    {
        OrganizationId org = OrganizationId.NewVersion7();
        StorageObjectRecord committed = await this.SeedAsync(org, TimeSpan.FromDays(3), StorageObjectStatus.Committed).ConfigureAwait(true);

        await this.Create().SweepAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Empty(_inspector.DeletedKeys);
        Assert.NotNull(await _store.GetObjectAsync(org, committed.Id).ConfigureAwait(true));
    }

    [Fact]
    public async Task Sweep_RowKept_WhenObjectDeleteFails()
    {
        OrganizationId org = OrganizationId.NewVersion7();
        StorageObjectRecord stuck = await this.SeedAsync(org, TimeSpan.FromHours(2)).ConfigureAwait(true);
        _ = _inspector.FailingDeleteKeys.Add(stuck.ObjectKey);

        await this.Create().SweepAsync(CancellationToken.None).ConfigureAwait(true);
        Assert.NotNull(await _store.GetObjectAsync(org, stuck.Id).ConfigureAwait(true));

        // Next pass succeeds once the object store recovers.
        _ = _inspector.FailingDeleteKeys.Remove(stuck.ObjectKey);
        await this.Create().SweepAsync(CancellationToken.None).ConfigureAwait(true);
        Assert.Null(await _store.GetObjectAsync(org, stuck.Id).ConfigureAwait(true));
    }

    [Fact]
    public async Task Sweep_OneOrganizationFailing_DoesNotBlockOthers()
    {
        OrganizationId bad = OrganizationId.NewVersion7();
        OrganizationId good = OrganizationId.NewVersion7();
        _ = await this.SeedAsync(bad, TimeSpan.FromHours(2)).ConfigureAwait(true);
        StorageObjectRecord ok = await this.SeedAsync(good, TimeSpan.FromHours(2)).ConfigureAwait(true);
        ThrowingStore throwing = new(_store, bad);
        StoragePendingObjectSweeper sweeper = new(throwing, _inspector, _time, TimeSpan.FromMinutes(10), s_retention, 100, NullLogger.Instance);

        await sweeper.SweepAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Null(await _store.GetObjectAsync(good, ok.Id).ConfigureAwait(true));
    }

    [Fact]
    public async Task Sweep_IsOrganizationScoped_OrgBRowNeverDeletedByOrgAList()
    {
        OrganizationId orgA = OrganizationId.NewVersion7();
        OrganizationId orgB = OrganizationId.NewVersion7();
        StorageObjectRecord a = await this.SeedAsync(orgA, TimeSpan.FromHours(2)).ConfigureAwait(true);
        StorageObjectRecord b = await this.SeedAsync(orgB, TimeSpan.FromMinutes(5)).ConfigureAwait(true);

        IReadOnlyList<PendingObjectRef> listedForA = await _store.ListExpiredPendingObjectsAsync(orgA, _time.GetUtcNow() - s_retention, 100).ConfigureAwait(true);
        Assert.Equal(a.Id, Assert.Single(listedForA).Id);
        Assert.False(await _store.DeletePendingObjectAsync(orgA, b.Id).ConfigureAwait(true));

        await this.Create().SweepAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Null(await _store.GetObjectAsync(orgA, a.Id).ConfigureAwait(true));
        Assert.NotNull(await _store.GetObjectAsync(orgB, b.Id).ConfigureAwait(true));
    }

    private sealed class ThrowingStore(Nx.Abstractions.Storage.IStorageObjectStore inner, OrganizationId failing)
        : Nx.Abstractions.Storage.IStorageObjectStore
    {
        public Task CreatePendingObjectAsync(OrganizationId organizationId, StorageObjectRecord record, CancellationToken ct = default)
            => inner.CreatePendingObjectAsync(organizationId, record, ct);

        public Task<StorageObjectRecord?> GetObjectAsync(OrganizationId organizationId, StorageObjectId objectId, CancellationToken ct = default)
            => inner.GetObjectAsync(organizationId, objectId, ct);

        public Task<bool> CommitObjectAsync(OrganizationId organizationId, StorageObjectId objectId, MemberId uploaderId, DateTimeOffset committedAtUtc, CancellationToken ct = default)
            => inner.CommitObjectAsync(organizationId, objectId, uploaderId, committedAtUtc, ct);

        public Task<IReadOnlyList<OrganizationId>> ListOrganizationIdsAsync(CancellationToken ct = default)
            => inner.ListOrganizationIdsAsync(ct);

        public Task<IReadOnlyList<PendingObjectRef>> ListExpiredPendingObjectsAsync(OrganizationId organizationId, DateTimeOffset createdBeforeUtc, int limit, CancellationToken ct = default)
            => organizationId == failing
                ? throw new InvalidOperationException("simulated organization failure")
                : inner.ListExpiredPendingObjectsAsync(organizationId, createdBeforeUtc, limit, ct);

        public Task<bool> DeletePendingObjectAsync(OrganizationId organizationId, StorageObjectId objectId, CancellationToken ct = default)
            => inner.DeletePendingObjectAsync(organizationId, objectId, ct);
    }
}
