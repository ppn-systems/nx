// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Storage;
using Nx.Application.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Storage;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Storage;

public sealed class StoragePendingObjectSweeperTests
{
    private static readonly TimeSpan s_retention = StorageDomainPolicy.PendingUploadRetention;

    private readonly InMemoryStorageObjectStore _store = new();
    private readonly FakeStoredObjectInspector _inspector = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));

    private StoragePendingObjectSweeper Create()
        => new(_store, _inspector, _time, TimeSpan.FromMinutes(10), s_retention, 100, NullLogger.Instance);

    private async Task<StorageObjectRecord> SeedAsync(OrganizationId organization, TimeSpan age, StorageObjectStatus status = StorageObjectStatus.Pending)
    {
        StorageObjectId id = StorageObjectId.NewVersion7();
        StorageObjectRecord record = new()
        {
            OrganizationId = organization,
            Id = id,
            UploaderId = MemberId.NewVersion7(),
            Purpose = Nx.Contracts.Storage.StorageObjectPurpose.ChatAttachment,
            ObjectKey = $"{organization.Value:N}/attachments/{id.Value:N}",
            OriginalFileName = "f.bin",
            ContentType = "application/octet-stream",
            SizeBytes = 5,
            Status = status,
            CreatedAt = _time.GetUtcNow() - age,
        };
        await _store.CreatePendingObjectAsync(organization, record).ConfigureAwait(false);
        return record;
    }

    [Fact]
    public async Task Sweep_DeletesRowThenObject_ForExpiredPending()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        StorageObjectRecord old = await this.SeedAsync(organization, TimeSpan.FromHours(2)).ConfigureAwait(true);

        await this.Create().SweepAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal([old.ObjectKey], _inspector.DeletedKeys);
        Assert.Null(await _store.GetObjectAsync(organization, old.Id).ConfigureAwait(true));
    }

    [Fact]
    public async Task Sweep_KeepsPendingYoungerThanRetention()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        StorageObjectRecord young = await this.SeedAsync(organization, TimeSpan.FromMinutes(30)).ConfigureAwait(true);

        await this.Create().SweepAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Empty(_inspector.DeletedKeys);
        Assert.NotNull(await _store.GetObjectAsync(organization, young.Id).ConfigureAwait(true));
    }

    [Fact]
    public async Task Sweep_KeepsCommitted()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        StorageObjectRecord committed = await this.SeedAsync(organization, TimeSpan.FromDays(3), StorageObjectStatus.Committed).ConfigureAwait(true);

        await this.Create().SweepAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Empty(_inspector.DeletedKeys);
        Assert.NotNull(await _store.GetObjectAsync(organization, committed.Id).ConfigureAwait(true));
    }

    [Fact]
    public async Task Sweep_ObjectDeleteFails_RowAlreadyRemoved_NoCommittedRowWithoutObject()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        StorageObjectRecord stuck = await this.SeedAsync(organization, TimeSpan.FromHours(2)).ConfigureAwait(true);
        _ = _inspector.FailingDeleteKeys.Add(stuck.ObjectKey);

        await this.Create().SweepAsync(CancellationToken.None).ConfigureAwait(true);

        // The row is claimed first; a failed object delete leaves only a harmless orphaned object, never a row pointing at nothing.
        Assert.Null(await _store.GetObjectAsync(organization, stuck.Id).ConfigureAwait(true));
        Assert.Equal([stuck.ObjectKey], _inspector.DeletedKeys);
    }

    [Fact]
    public async Task Sweep_ConcurrentCommit_NeverLeavesCommittedRowWithoutObject()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        StorageObjectRecord item = await this.SeedAsync(organization, TimeSpan.FromHours(2)).ConfigureAwait(true);
        CommitBeforeDeleteStore racing = new(_store, item);
        StoragePendingObjectSweeper sweeper = new(racing, _inspector, _time, TimeSpan.FromMinutes(10), s_retention, 100, NullLogger.Instance);

        await sweeper.SweepAsync(CancellationToken.None).ConfigureAwait(true);

        // The commit won the race: the row is committed and the object must not have been deleted.
        StorageObjectRecord? row = await _store.GetObjectAsync(organization, item.Id).ConfigureAwait(true);
        Assert.Equal(StorageObjectStatus.Committed, row!.Status);
        Assert.Empty(_inspector.DeletedKeys);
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
    public async Task Sweep_StaffPassFailing_StillRunsTheGeneralPass_AndLogsTheTypeOnly()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        StorageObjectRecord old = await this.SeedAsync(organization, TimeSpan.FromHours(2)).ConfigureAwait(true);
        ThrowingStore throwing = new(_store, OrganizationId.NewVersion7(), new InvalidOperationException("SENTINEL staff-records/key"));
        LineLogger log = new();
        StoragePendingObjectSweeper sweeper = new(throwing, _inspector, _time, TimeSpan.FromMinutes(10), s_retention, 100, log);

        await sweeper.SweepAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Null(await _store.GetObjectAsync(organization, old.Id).ConfigureAwait(true));
        Assert.Contains(log.Lines, static line => line.Contains("unfiled staff uploads", StringComparison.Ordinal) && line.Contains(nameof(InvalidOperationException), StringComparison.Ordinal));
        Assert.DoesNotContain(log.Lines, static line => line.Contains("SENTINEL", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Sweep_StaffPassCancelled_IsNotSwallowed()
    {
        OrganizationId organization = OrganizationId.NewVersion7();
        StorageObjectRecord old = await this.SeedAsync(organization, TimeSpan.FromHours(2)).ConfigureAwait(true);
        ThrowingStore throwing = new(_store, OrganizationId.NewVersion7(), new OperationCanceledException());
        StoragePendingObjectSweeper sweeper = new(throwing, _inspector, _time, TimeSpan.FromMinutes(10), s_retention, 100, NullLogger.Instance);

        _ = await Assert.ThrowsAsync<OperationCanceledException>(() => sweeper.SweepAsync(CancellationToken.None)).ConfigureAwait(true);

        Assert.NotNull(await _store.GetObjectAsync(organization, old.Id).ConfigureAwait(true));
    }

    [Fact]
    public async Task Sweep_IsOrganizationScoped_OrganizationBRowNeverDeletedByOrganizationAList()
    {
        OrganizationId organizationA = OrganizationId.NewVersion7();
        OrganizationId organizationB = OrganizationId.NewVersion7();
        StorageObjectRecord a = await this.SeedAsync(organizationA, TimeSpan.FromHours(2)).ConfigureAwait(true);
        StorageObjectRecord b = await this.SeedAsync(organizationB, TimeSpan.FromMinutes(5)).ConfigureAwait(true);

        IReadOnlyList<PendingObjectRef> listedForA = await _store.ListExpiredPendingObjectsAsync(organizationA, _time.GetUtcNow() - s_retention, 100).ConfigureAwait(true);
        Assert.Equal(a.Id, Assert.Single(listedForA).Id);
        Assert.Empty(await _store.DeleteExpiredPendingObjectsAsync(organizationA, [b.Id], _time.GetUtcNow()).ConfigureAwait(true));

        await this.Create().SweepAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Null(await _store.GetObjectAsync(organizationA, a.Id).ConfigureAwait(true));
        Assert.NotNull(await _store.GetObjectAsync(organizationB, b.Id).ConfigureAwait(true));
    }

    private sealed class ThrowingStore(Nx.Abstractions.Storage.IStorageObjectStore inner, OrganizationId failing, Exception? staffFailure = null)
        : Nx.Abstractions.Storage.IStorageObjectStore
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
            => organizationId == failing
                ? throw new InvalidOperationException("simulated organization failure")
                : inner.ListExpiredPendingObjectsAsync(organizationId, createdBeforeUtc, limit, ct);

        public Task<IReadOnlyList<StorageObjectId>> DeleteExpiredPendingObjectsAsync(OrganizationId organizationId, IReadOnlyList<StorageObjectId> objectIds, DateTimeOffset createdBeforeUtc, CancellationToken ct = default)
            => inner.DeleteExpiredPendingObjectsAsync(organizationId, objectIds, createdBeforeUtc, ct);

        public Task QueueAbandonedStaffUploadsAsync(OrganizationId organizationId, DateTimeOffset createdBeforeUtc, DateTimeOffset nowUtc, int limit, CancellationToken ct = default)
            => staffFailure is null
                ? inner.QueueAbandonedStaffUploadsAsync(organizationId, createdBeforeUtc, nowUtc, limit, ct)
                : throw staffFailure;

        public Task<IReadOnlyList<PendingObjectRef>> ListAbandonedStaffDeletionsAsync(OrganizationId organizationId, int limit, CancellationToken ct = default)
            => inner.ListAbandonedStaffDeletionsAsync(organizationId, limit, ct);

        public Task<IReadOnlyList<PendingObjectDeletion>> ListObjectsPendingDeletionAsync(OrganizationId organizationId, DateTimeOffset nowUtc, int limit, CancellationToken ct = default)
            => inner.ListObjectsPendingDeletionAsync(organizationId, nowUtc, limit, ct);

        public Task<int> CompleteObjectDeletionsAsync(OrganizationId organizationId, IReadOnlyList<StorageObjectId> objectIds, CancellationToken ct = default)
            => inner.CompleteObjectDeletionsAsync(organizationId, objectIds, ct);

        public Task RecordObjectDeletionFailuresAsync(OrganizationId organizationId, IReadOnlyList<ObjectDeletionRetry> retries, CancellationToken ct = default)
            => inner.RecordObjectDeletionFailuresAsync(organizationId, retries, ct);
    }

    private sealed class CommitBeforeDeleteStore(Nx.Abstractions.Storage.IStorageObjectStore inner, StorageObjectRecord item)
        : Nx.Abstractions.Storage.IStorageObjectStore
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
            // The uploader completes between the sweeper's list and its guarded delete.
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

    private sealed class LineLogger : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Lines.Add(formatter(state, exception) + exception);
    }
}
