// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Retention;
using Nx.Abstractions.Storage;
using Nx.Application.Retention;
using Nx.Application.Storage;
using Nx.Application.Tests.Retention;
using Nx.Domain.Identifiers;
using Nx.Domain.Retention;
using Nx.Domain.Storage;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Storage;

/// <summary>Statement counts and per-row outcomes of the storage delete queue and pending-upload sweep over the in-memory store.</summary>
public sealed class StorageQueueRoundTripTests
{
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly InMemoryStorageObjectStore _store = new();
    private readonly FakeStoredObjectInspector _inspector = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));

    private StoragePendingObjectSweeper Sweeper(IStorageObjectStore? store = null)
        => new(store ?? _store, _inspector, _time, TimeSpan.FromMinutes(10), StorageDomainPolicy.PendingUploadRetention, 100, NullLogger.Instance);

    private RetentionPurgeService Purger()
        => new(
            Substitute.For<IRetentionStore>(),
            _store,
            _inspector,
            new GlobalRetentionPolicyProvider(RetentionPolicy.Defaults),
            _time,
            RetentionFailureLogger.Instance,
            500,
            20);

    private StorageObjectRecord Seed(StorageObjectStatus status, TimeSpan age, string? key = null)
    {
        StorageObjectId id = StorageObjectId.NewVersion7();
        StorageObjectRecord record = new()
        {
            OrganizationId = _organization,
            Id = id,
            UploaderId = MemberId.NewVersion7(),
            ObjectKey = key ?? $"{_organization.Value:N}/attachments/{id.Value:N}",
            OriginalFileName = "f.bin",
            ContentType = "application/octet-stream",
            SizeBytes = 5,
            Status = status,
            CreatedAt = _time.GetUtcNow() - age,
        };
        _store.CreatePendingObjectAsync(_organization, record).GetAwaiter().GetResult();
        return record;
    }

    private StorageObjectRecord Queue(string? key = null)
    {
        StorageObjectRecord record = this.Seed(StorageObjectStatus.Committed, TimeSpan.Zero, key);
        _store.QueueForDeletion(_organization, record.Id, _time.GetUtcNow());
        return record;
    }

    [Fact]
    public async Task Sweep_TwentyFiveExpiredPendingRows_ClaimsInOneStatement()
    {
        List<StorageObjectRecord> rows = [];
        for (int i = 0; i < 25; i++)
        {
            rows.Add(this.Seed(StorageObjectStatus.Pending, TimeSpan.FromHours(2)));
        }

        await this.Sweeper().SweepAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, _store.ClaimStatementCount);
        Assert.Equal(25, _inspector.DeletedKeys.Count);
        foreach (StorageObjectRecord row in rows)
        {
            Assert.Null(await _store.GetObjectAsync(_organization, row.Id).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task Sweep_NothingExpired_RunsNoClaimStatement()
    {
        _ = this.Seed(StorageObjectStatus.Pending, TimeSpan.FromMinutes(1));
        _ = this.Seed(StorageObjectStatus.Committed, TimeSpan.FromHours(5));

        await this.Sweeper().SweepAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(0, _store.ClaimStatementCount);
        Assert.Empty(_inspector.DeletedKeys);
    }

    [Fact]
    public async Task Sweep_ClaimReturnsOnlyRowsStillPending_ObjectDeletedOnlyForThose()
    {
        StorageObjectRecord a = this.Seed(StorageObjectStatus.Pending, TimeSpan.FromHours(2));
        StorageObjectRecord committed = this.Seed(StorageObjectStatus.Pending, TimeSpan.FromHours(2));
        StorageObjectRecord c = this.Seed(StorageObjectStatus.Pending, TimeSpan.FromHours(2));

        await this.Sweeper(new CommitBeforeClaimStore(_store, committed)).SweepAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.NotNull(await _store.GetObjectAsync(_organization, committed.Id).ConfigureAwait(true));
        Assert.DoesNotContain(committed.ObjectKey, _inspector.DeletedKeys);
        Assert.Contains(a.ObjectKey, _inspector.DeletedKeys);
        Assert.Contains(c.ObjectKey, _inspector.DeletedKeys);
        Assert.Equal(2, _inspector.DeletedKeys.Count);
    }

    [Fact]
    public async Task Purge_TenConfirmedObjects_CompletesInOneStatement()
    {
        List<StorageObjectRecord> rows = [];
        for (int i = 0; i < 10; i++)
        {
            rows.Add(this.Queue());
        }

        RetentionPassResult result = await this.Purger().PurgeOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(10, result.ObjectsDeleted);
        Assert.Equal(1, _store.CompleteStatementCount);
        Assert.Equal(0, _store.FailureStatementCount);
        Assert.Equal(0, _store.CountObjects(_organization));
    }

    [Fact]
    public async Task Purge_MixedOutcomes_OneCompleteAndOneFailureStatement_WithPerObjectBackoff()
    {
        StorageObjectRecord failA = this.Queue("fail-a");
        StorageObjectRecord failB = this.Queue("fail-b");
        _ = this.Queue();
        _ = this.Queue();
        _ = this.Queue();
        _ = _inspector.FailingDeleteKeys.Add(failA.ObjectKey);
        _ = _inspector.FailingDeleteKeys.Add(failB.ObjectKey);

        RetentionPassResult result = await this.Purger().PurgeOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, _store.CompleteStatementCount);
        Assert.Equal(1, _store.FailureStatementCount);
        Assert.Equal(3, result.ObjectsDeleted);
        Assert.Equal(2, result.ObjectsDeferred);
        DateTimeOffset expected = _time.GetUtcNow() + ObjectDeletionBackoff.Delay(1);
        Assert.Equal((1, expected), _store.GetDeletionState(_organization, failA.Id)!.Value);
        Assert.Equal((1, expected), _store.GetDeletionState(_organization, failB.Id)!.Value);
    }

    [Fact]
    public async Task Purge_FailuresWithDifferentAttemptCounts_GetTheirOwnNextAttempt()
    {
        StorageObjectRecord a = this.Queue("a");
        _ = _inspector.FailingDeleteKeys.Add(a.ObjectKey);
        RetentionPurgeService purger = this.Purger();
        _ = await purger.PurgeOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);

        _time.Advance(ObjectDeletionBackoff.Delay(1));
        StorageObjectRecord b = this.Queue("b");
        _ = _inspector.FailingDeleteKeys.Add(b.ObjectKey);
        _ = await purger.PurgeOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);

        DateTimeOffset now = _time.GetUtcNow();
        Assert.Equal((2, now + ObjectDeletionBackoff.Delay(2)), _store.GetDeletionState(_organization, a.Id)!.Value);
        Assert.Equal((1, now + ObjectDeletionBackoff.Delay(1)), _store.GetDeletionState(_organization, b.Id)!.Value);
    }

    [Fact]
    public async Task Purge_NothingDue_RunsNoQueueStatement()
    {
        _ = await this.Purger().PurgeOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(0, _store.CompleteStatementCount);
        Assert.Equal(0, _store.FailureStatementCount);
    }

    [Fact]
    public async Task Purge_SharedBlob_IsNotDeletedFromTheInspector_ButRowIsCompletedInTheBatch()
    {
        StorageObjectRecord queued = this.Queue("shared");
        StorageObjectRecord live = this.Seed(StorageObjectStatus.Committed, TimeSpan.Zero, queued.ObjectKey);

        RetentionPassResult result = await this.Purger().PurgeOrganizationAsync(_organization, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, result.ObjectsDeleted);
        Assert.Empty(_inspector.DeletedKeys);
        Assert.Null(await _store.GetObjectAsync(_organization, queued.Id).ConfigureAwait(true));
        Assert.NotNull(await _store.GetObjectAsync(_organization, live.Id).ConfigureAwait(true));
    }

    private sealed class CommitBeforeClaimStore(IStorageObjectStore inner, StorageObjectRecord item) : IStorageObjectStore
    {
        public Task CreatePendingObjectAsync(OrganizationId organizationId, StorageObjectRecord record, CancellationToken ct = default)
            => inner.CreatePendingObjectAsync(organizationId, record, ct);

        public Task<StorageObjectRecord?> GetObjectAsync(OrganizationId organizationId, StorageObjectId objectId, CancellationToken ct = default)
            => inner.GetObjectAsync(organizationId, objectId, ct);

        public Task<bool> CommitObjectAsync(OrganizationId organizationId, StorageObjectId objectId, MemberId uploaderId, DateTimeOffset committedAtUtc, CancellationToken ct = default)
            => inner.CommitObjectAsync(organizationId, objectId, uploaderId, committedAtUtc, ct);

        public Task<bool> CloneCommittedObjectAsync(OrganizationId organizationId, StorageObjectId sourceObjectId, StorageObjectId cloneObjectId, RoomId destinationRoomId, MemberId uploaderId, DateTimeOffset nowUtc, CancellationToken ct = default)
            => inner.CloneCommittedObjectAsync(organizationId, sourceObjectId, cloneObjectId, destinationRoomId, uploaderId, nowUtc, ct);

        public Task<AttachmentSendFacts?> GetAttachmentSendFactsAsync(OrganizationId organizationId, StorageObjectId objectId, MemberId senderId, Guid clientMessageId, CancellationToken ct = default)
            => inner.GetAttachmentSendFactsAsync(organizationId, objectId, senderId, clientMessageId, ct);

        public Task<IReadOnlyList<OrganizationId>> ListOrganizationIdsAsync(CancellationToken ct = default)
            => inner.ListOrganizationIdsAsync(ct);

        public Task<IReadOnlyList<PendingObjectRef>> ListExpiredPendingObjectsAsync(OrganizationId organizationId, DateTimeOffset createdBeforeUtc, int limit, CancellationToken ct = default)
            => inner.ListExpiredPendingObjectsAsync(organizationId, createdBeforeUtc, limit, ct);

        public async Task<IReadOnlyList<StorageObjectId>> DeleteExpiredPendingObjectsAsync(OrganizationId organizationId, IReadOnlyList<StorageObjectId> objectIds, DateTimeOffset createdBeforeUtc, CancellationToken ct = default)
        {
            // The uploader completes between the sweeper's list and its claim.
            _ = await inner.CommitObjectAsync(organizationId, item.Id, item.UploaderId, DateTimeOffset.UtcNow, ct).ConfigureAwait(false);
            return await inner.DeleteExpiredPendingObjectsAsync(organizationId, objectIds, createdBeforeUtc, ct).ConfigureAwait(false);
        }

        public Task QueueAbandonedStaffUploadsAsync(OrganizationId organizationId, DateTimeOffset createdBeforeUtc, DateTimeOffset nowUtc, int limit, CancellationToken ct = default)
            => inner.QueueAbandonedStaffUploadsAsync(organizationId, createdBeforeUtc, nowUtc, limit, ct);

        public Task<IReadOnlyList<PendingObjectRef>> ListAbandonedStaffDeletionsAsync(OrganizationId organizationId, int limit, CancellationToken ct = default)
            => inner.ListAbandonedStaffDeletionsAsync(organizationId, limit, ct);

        public Task<IReadOnlyList<PendingObjectDeletion>> ListObjectsPendingDeletionAsync(OrganizationId organizationId, DateTimeOffset nowUtc, int limit, CancellationToken ct = default)
            => inner.ListObjectsPendingDeletionAsync(organizationId, nowUtc, limit, ct);

        public Task<int> CompleteObjectDeletionsAsync(OrganizationId organizationId, IReadOnlyList<StorageObjectId> objectIds, CancellationToken ct = default)
            => inner.CompleteObjectDeletionsAsync(organizationId, objectIds, ct);

        public Task RecordObjectDeletionFailuresAsync(OrganizationId organizationId, IReadOnlyList<ObjectDeletionRetry> retries, CancellationToken ct = default)
            => inner.RecordObjectDeletionFailuresAsync(organizationId, retries, ct);
    }
}
