// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Nx.Abstractions.Persistence.Retention;
using Nx.Application.Retention;
using Nx.Domain.Identifiers;
using Nx.Domain.Retention;
using Nx.Domain.Storage;
using Nx.Host.Configuration;
using Nx.Host.Retention;
using Nx.Host.Tests.Fixtures;
using Nx.Server.TestDoubles.Storage;
using Xunit;

namespace Nx.Host.Tests.Storage;

/// <summary>Timing and wiring of <see cref="RetentionPurgeWorker"/> (no database).</summary>
public sealed class RetentionPurgeWorkerTests : IDisposable
{
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly IRetentionStore _retention = Substitute.For<IRetentionStore>();
    private readonly InMemoryStorageObjectStore _objects = new();
    private readonly RecordingTimeProvider _time = new(new DateTimeOffset(2026, 12, 19, 9, 0, 0, TimeSpan.Zero));
    private readonly SemaphoreSlim _passStarted = new(0);

    public RetentionPurgeWorkerTests()
    {
        _ = _retention.ListOrganizationRetentionStateAsync(Arg.Any<CancellationToken>())
            .Returns([new OrganizationRetentionState(_organization, false)]);
        _retention
            .When(static r => r.TombstoneExpiredMessagesAsync(
                Arg.Any<OrganizationId>(), Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()))
            .Do(_ => _passStarted.Release());
    }

    public void Dispose() => _passStarted.Dispose();

    [Fact]
    public async Task Worker_TicksAtConfiguredInterval_ViaFakeTimeProvider()
    {
        RetentionOptions options = RetentionOptions.Parse(null, "15", null, null, null, null, null);
        using CancellationTokenSource cts = new();
        Task run = this.Worker(options, inspector: new FakeStoredObjectInspector()).RunAsync(cts.Token);

        // No pass before the first interval has elapsed.
        Assert.Equal(TimeSpan.FromMinutes(15), Assert.Single(_time.TimerPeriods));
        _time.Advance(TimeSpan.FromMinutes(14));
        Assert.Equal(0, this.PassCount());

        await this.WaitForPassesAsync(1, TimeSpan.FromMinutes(1)).ConfigureAwait(true);
        await this.WaitForPassesAsync(2, TimeSpan.FromMinutes(15)).ConfigureAwait(true);

        await cts.CancelAsync().ConfigureAwait(true);
        await run.ConfigureAwait(true);
    }

    [Fact]
    public async Task Worker_DisabledOption_DoesNotStart()
    {
        RetentionOptions options = RetentionOptions.Parse("false", null, null, null, null, null, null);

        await this.Worker(options, inspector: new FakeStoredObjectInspector()).RunAsync(CancellationToken.None).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromDays(1));

        Assert.Equal(0, this.PassCount());
    }

    [Fact]
    public async Task Worker_UnavailableInspector_StillTombstonesButDoesNotDeleteObjects()
    {
        StorageObjectId id = StorageObjectId.NewVersion7();
        await _objects.CreatePendingObjectAsync(_organization, new StorageObjectRecord
        {
            OrganizationId = _organization,
            Id = id,
            UploaderId = MemberId.NewVersion7(),
            ObjectKey = "k",
            OriginalFileName = "f",
            ContentType = "application/pdf",
            SizeBytes = 1,
            Status = StorageObjectStatus.Committed,
            CreatedAt = _time.GetUtcNow(),
        }).ConfigureAwait(true);
        _objects.QueueForDeletion(_organization, id, _time.GetUtcNow());
        using CancellationTokenSource cts = new();
        Task run = this.Worker(RetentionOptions.Parse(null, "5", null, null, null, null, null), inspector: null).RunAsync(cts.Token);

        await this.WaitForPassesAsync(1, TimeSpan.FromMinutes(5)).ConfigureAwait(true);
        await cts.CancelAsync().ConfigureAwait(true);
        await run.ConfigureAwait(true);

        _ = await _retention.Received().TombstoneExpiredMessagesAsync(
            _organization, Arg.Any<DateTimeOffset>(), Arg.Any<DateTimeOffset>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        StorageObjectRecord? row = await _objects.GetObjectAsync(_organization, id).ConfigureAwait(true);
        Assert.Equal(StorageObjectStatus.PendingDelete, row!.Status);
    }

    private int PassCount()
        => _retention.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == nameof(IRetentionStore.TombstoneExpiredMessagesAsync));

    private async Task WaitForPassesAsync(int expected, TimeSpan advanceBy)
    {
        _time.Advance(advanceBy);
        Assert.True(await _passStarted.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true), "Timed out waiting for a purge pass.");
        Assert.True(this.PassCount() >= expected);
    }

    private RetentionPurgeWorker Worker(RetentionOptions options, Nx.Abstractions.Storage.IStoredObjectInspector? inspector)
        => new(
            new RetentionPurgeService(
                _retention,
                _objects,
                inspector,
                new GlobalRetentionPolicyProvider(RetentionPolicy.Defaults),
                _time,
                NullLogger.Instance),
            options,
            _time,
            NullLogger.Instance);
}
