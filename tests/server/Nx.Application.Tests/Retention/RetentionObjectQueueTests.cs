// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Retention;
using Nx.Abstractions.Storage;
using Nx.Application.Retention;
using Nx.Domain.Identifiers;
using Nx.Domain.Retention;
using Nx.Domain.Storage;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Application.Tests.Retention;

/// <summary>How one pass of <see cref="RetentionPurgeService"/> empties the queue of stored objects (no database).</summary>
public sealed class RetentionObjectQueueTests
{
    private static readonly TimeSpan s_callTime = TimeSpan.FromSeconds(10);

    private readonly OrganizationId _organizationA = OrganizationId.NewVersion7();
    private readonly OrganizationId _organizationB = OrganizationId.NewVersion7();
    private readonly IRetentionStore _retention = Substitute.For<IRetentionStore>();
    private readonly InMemoryStorageObjectStore _objects = new();
    private readonly CapturingLogger _logger = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 31, 9, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task DueFilesOfMoreThanOneBatch_AllGoInOnePass()
    {
        List<StorageObjectId> ids = this.QueueObjects(_organizationA, 250);
        FakeStoredObjectInspector inspector = new();

        RetentionPassResult result = await this.Service(inspector).PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(250, result.ObjectsDeleted);
        Assert.Equal(0, result.ObjectsDeferred);
        Assert.Equal(250, inspector.DeletedKeys.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(0, this.Remaining(_organizationA, ids));
    }

    [Fact]
    public async Task OnePass_RunsNoMoreBatchesThanTheCap()
    {
        List<StorageObjectId> ids = this.QueueObjects(_organizationA, 250);

        RetentionPassResult result = await this.Service(new FakeStoredObjectInspector(), maxBatches: 2)
            .PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(200, result.ObjectsDeleted);
        Assert.Equal(50, this.Remaining(_organizationA, ids));
    }

    [Fact]
    public async Task Deletions_RunFourSideBySide()
    {
        _ = this.QueueObjects(_organizationA, 10);
        GatedInspector inspector = new();

        Task<RetentionPassResult> pass = this.Service(inspector).PurgeOrganizationAsync(_organizationA, CancellationToken.None);

        // Everything before the first answer of the store is synchronous over these doubles.
        Assert.Equal(4, inspector.Started);
        inspector.Release();
        Assert.Equal(10, (await pass.ConfigureAwait(true)).ObjectsDeleted);
        Assert.Equal(10, inspector.Started);
    }

    [Fact]
    public async Task SilentStore_IsAskedAHandfulOfTimes_AndEndsTheFilesOfThePassForAll()
    {
        List<StorageObjectId> first = this.QueueObjects(_organizationA, 250);
        List<StorageObjectId> second = this.QueueObjects(_organizationB, 250);
        OrganizationId third = OrganizationId.NewVersion7();
        List<StorageObjectId> untouched = this.QueueObjects(third, 250);
        this.ListOrganizations(_organizationA, _organizationB, third);
        SilentInspector inspector = new(_time);
        DateTimeOffset started = _time.GetUtcNow();

        await this.Service(inspector, logger: _logger).PurgeAllAsync(CancellationToken.None).ConfigureAwait(true);

        // Two groups of four for each of the two organizations it takes, and one probe for each; the third is not asked.
        Assert.Equal(16, inspector.Deletes);
        Assert.Equal(2, inspector.Heads);
        Assert.Equal(18 * s_callTime, _time.GetUtcNow() - started);
        Assert.Equal(8, this.Attempted(_organizationA, first));
        Assert.Equal(8, this.Attempted(_organizationB, second));
        Assert.Equal(0, this.Attempted(third, untouched));
        Assert.Equal(250, this.Remaining(third, untouched));
        Assert.Contains(_logger.Messages, m => m.Contains("deferred", StringComparison.OrdinalIgnoreCase) && m.Contains(third.Value.ToString(), StringComparison.Ordinal) && m.Contains("20", StringComparison.Ordinal));
        string givenUp = Assert.Single(_logger.Messages, m => m.Contains("gave up the object store", StringComparison.Ordinal));
        Assert.Contains(_organizationB.Value.ToString(), givenUp, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SilentStore_WithOneFilePerOrganization_IsNotAskedForEveryOrganization()
    {
        OrganizationId[] organizations = [.. Enumerable.Range(0, 20).Select(static _ => OrganizationId.NewVersion7())];
        foreach (OrganizationId organization in organizations)
        {
            _ = this.QueueObjects(organization, 1);
        }

        this.ListOrganizations(organizations);
        SilentInspector inspector = new(_time);

        await this.Service(inspector).PurgeAllAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(2 * RetentionPurgeService.FailuresInARow, inspector.Deletes);
        Assert.Equal(2, inspector.Heads);
    }

    [Fact]
    public async Task StoreThatRefusesOneOrganization_LeavesItsRestForTheNextPass_AndServesTheNext()
    {
        List<StorageObjectId> refused = this.QueueObjects(_organizationA, 30, "refused");
        List<StorageObjectId> other = this.QueueObjects(_organizationB, 30);
        this.ListOrganizations(_organizationA, _organizationB);
        FakeStoredObjectInspector inspector = new();
        foreach (StorageObjectId id in refused)
        {
            _ = inspector.FailingDeleteKeys.Add(Key("refused", id));
        }

        await this.Service(inspector).PurgeAllAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(8, this.Attempted(_organizationA, refused));
        Assert.Equal(30, this.Remaining(_organizationA, refused));
        Assert.Equal(0, this.Remaining(_organizationB, other));
        _ = Assert.Single(inspector.HeadKeys);
    }

    [Fact]
    public async Task ObjectsOfOneOrganizationThatAlsoGetNoProbeAnswer_DoNotEndTheOthers()
    {
        List<StorageObjectId> broken = this.QueueObjects(_organizationA, 30, "broken");
        List<StorageObjectId> other = this.QueueObjects(_organizationB, 30);
        this.ListOrganizations(_organizationA, _organizationB);

        await this.Service(new BrokenKeysInspector("broken")).PurgeAllAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(30, this.Remaining(_organizationA, broken));
        Assert.Equal(0, this.Remaining(_organizationB, other));
    }

    [Fact]
    public async Task HoldSetWhileABatchIsDeleted_KeepsTheFilesPastThatBatch()
    {
        RoomId room = new(Guid.CreateVersion7());
        List<StorageObjectId> ids = this.QueueObjects(_organizationA, 50, room: room);
        GatedInspector inspector = new();

        Task<RetentionPassResult> pass = this.Service(inspector).PurgeOrganizationAsync(_organizationA, CancellationToken.None);
        _objects.HoldRoom(_organizationA, room);
        inspector.Release();
        RetentionPassResult result = await pass.ConfigureAwait(true);

        // The batch that was listed before the hold goes; the next listing reads it.
        Assert.Equal(20, inspector.Started);
        Assert.Equal(20, result.ObjectsDeleted);
        Assert.Equal(30, this.Remaining(_organizationA, ids));
        Assert.Equal(0, this.Attempted(_organizationA, ids));
    }

    [Fact]
    public async Task FailuresThatAreNotInARow_StopNothing()
    {
        List<StorageObjectId> ids = this.QueueObjects(_organizationA, 40);
        FakeStoredObjectInspector inspector = new();
        for (int i = 0; i < ids.Count; i += 2)
        {
            _ = inspector.FailingDeleteKeys.Add(Key("key", ids[i]));
        }

        RetentionPassResult result = await this.Service(inspector).PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(40, inspector.DeletedKeys.Count);
        Assert.Equal(20, result.ObjectsDeleted);
        Assert.Equal(20, result.ObjectsDeferred);
        Assert.Empty(inspector.HeadKeys);
    }

    [Fact]
    public async Task OneOrganizationsQueue_DoesNotKeepTheNextWaiting()
    {
        List<StorageObjectId> slow = this.QueueObjects(_organizationA, 250);
        List<StorageObjectId> next = this.QueueObjects(_organizationB, 3);
        this.ListOrganizations(_organizationA, _organizationB);
        SlowInspector inspector = new(_time, TimeSpan.FromMinutes(1));

        await this.Service(inspector).PurgeAllAsync(CancellationToken.None).ConfigureAwait(true);

        // One call a minute: the fifth is the last one that starts inside the organization's time.
        Assert.Equal(245, this.Remaining(_organizationA, slow));
        Assert.Equal(0, this.Attempted(_organizationA, slow));
        Assert.Equal(0, this.Remaining(_organizationB, next));
    }

    [Fact]
    public async Task SharedFile_StaysInTheStore_AndOnlyTheQueuedRowGoes()
    {
        StorageObjectId queued = this.Create(_organizationA, "shared-blob", StorageObjectId.NewVersion7());
        StorageObjectId kept = this.Create(_organizationA, "shared-blob", StorageObjectId.NewVersion7());
        _objects.QueueForDeletion(_organizationA, queued, _time.GetUtcNow());
        FakeStoredObjectInspector inspector = new();

        RetentionPassResult result = await this.Service(inspector).PurgeOrganizationAsync(_organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(1, result.ObjectsDeleted);
        Assert.Empty(inspector.DeletedKeys);
        Assert.Equal(0, this.Remaining(_organizationA, [queued]));
        Assert.Equal(1, this.Remaining(_organizationA, [kept]));
    }

    private static string Key(string prefix, StorageObjectId id) => prefix + "-" + id.Value.ToString("N");

    private void ListOrganizations(params OrganizationId[] organizations)
        => _ = _retention.ListOrganizationRetentionStateAsync(Arg.Any<CancellationToken>())
            .Returns([.. organizations.Select(static o => new OrganizationRetentionState(o, false))]);

    private List<StorageObjectId> QueueObjects(OrganizationId organization, int count, string prefix = "key", RoomId? room = null)
    {
        List<StorageObjectId> ids = [];
        for (int i = 0; i < count; i++)
        {
            StorageObjectId id = StorageObjectId.NewVersion7();
            _ = this.Create(organization, Key(prefix, id), id, room);
            _objects.QueueForDeletion(organization, id, _time.GetUtcNow());
            ids.Add(id);
        }

        return ids;
    }

    private StorageObjectId Create(OrganizationId organization, string key, StorageObjectId id, RoomId? room = null)
    {
        _objects.CreatePendingObjectAsync(organization, new StorageObjectRecord
        {
            OrganizationId = organization,
            Id = id,
            RoomId = room,
            UploaderId = MemberId.NewVersion7(),
            ObjectKey = key,
            OriginalFileName = "f.bin",
            ContentType = "application/pdf",
            SizeBytes = 10,
            Status = StorageObjectStatus.Committed,
            CreatedAt = _time.GetUtcNow(),
        }).GetAwaiter().GetResult();
        return id;
    }

    private int Remaining(OrganizationId organization, List<StorageObjectId> ids)
        => ids.Count(id => _objects.GetObjectAsync(organization, id).GetAwaiter().GetResult() is not null);

    private int Attempted(OrganizationId organization, List<StorageObjectId> ids)
        => ids.Count(id => _objects.GetDeletionState(organization, id) is { Attempts: > 0 });

    private RetentionPurgeService Service(
        IStoredObjectInspector inspector,
        int maxBatches = RetentionPurgeService.DefaultMaxBatchesPerCall,
        ILogger? logger = null)
        => new(
            _retention,
            _objects,
            inspector,
            new GlobalRetentionPolicyProvider(RetentionPolicy.Defaults),
            _time,
            logger ?? RetentionFailureLogger.Instance,
            maxBatchesPerCall: maxBatches);

    /// <summary>Keys with the prefix can be neither deleted nor probed; the others are fine.</summary>
    private sealed class BrokenKeysInspector(string prefix) : IStoredObjectInspector
    {
        public Task<StoredObjectProbe> HeadAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct)
            => Task.FromResult(new StoredObjectProbe(
                objectKey.StartsWith(prefix, StringComparison.Ordinal) ? StoredObjectProbeStatus.Unavailable : StoredObjectProbeStatus.Missing,
                0,
                string.Empty));

        public Task<bool> DeleteAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct)
            => Task.FromResult(!objectKey.StartsWith(prefix, StringComparison.Ordinal));
    }

    private sealed class CapturingLogger : ILogger
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Messages.Add(formatter(state, exception));
    }

    /// <summary>Every call takes the whole call time and tells nothing.</summary>
    private sealed class SilentInspector(FakeTimeProvider time) : IStoredObjectInspector
    {
        public int Deletes { get; private set; }

        public int Heads { get; private set; }

        public Task<StoredObjectProbe> HeadAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct)
        {
            this.Heads++;
            time.Advance(s_callTime);
            return Task.FromResult(new StoredObjectProbe(StoredObjectProbeStatus.Unavailable, 0, string.Empty));
        }

        public Task<bool> DeleteAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct)
        {
            this.Deletes++;
            time.Advance(s_callTime);
            return Task.FromResult(false);
        }
    }

    private sealed class SlowInspector(FakeTimeProvider time, TimeSpan callTime) : IStoredObjectInspector
    {
        public Task<StoredObjectProbe> HeadAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct)
            => Task.FromResult(new StoredObjectProbe(StoredObjectProbeStatus.Missing, 0, string.Empty));

        public Task<bool> DeleteAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct)
        {
            time.Advance(callTime);
            return Task.FromResult(true);
        }
    }

    /// <summary>Answers no deletion until it is released.</summary>
    private sealed class GatedInspector : IStoredObjectInspector
    {
        private readonly TaskCompletionSource<bool> _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _started;

        public int Started => Volatile.Read(ref _started);

        public void Release() => _gate.SetResult(true);

        public Task<StoredObjectProbe> HeadAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct)
            => Task.FromResult(new StoredObjectProbe(StoredObjectProbeStatus.Missing, 0, string.Empty));

        public Task<bool> DeleteAsync(OrganizationId organizationId, StorageObjectId objectId, string objectKey, CancellationToken ct)
        {
            _ = Interlocked.Increment(ref _started);
            return _gate.Task;
        }
    }
}
