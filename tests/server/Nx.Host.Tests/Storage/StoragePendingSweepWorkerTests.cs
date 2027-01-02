// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Storage;
using Nx.Abstractions.Storage;
using Nx.Application.Storage;
using Nx.Domain.Identifiers;
using Nx.Host.Storage;
using Nx.Host.Tests.Fixtures;
using Xunit;

namespace Nx.Host.Tests.Storage;

public sealed class StoragePendingSweepWorkerTests
{
    [Fact]
    public async Task Run_WaitsOneInterval_GoesOnAfterAFailedPass_AndEndsOnTheStop()
    {
        FakeTimeProvider time = new();
        using SemaphoreSlim listed = new(0);
        int passes = 0;
        IOrganizationDirectory organizations = Substitute.For<IOrganizationDirectory>();
        _ = organizations.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns<Task<IReadOnlyList<OrganizationId>>>(call =>
        {
            passes++;
            _ = listed.Release();
            return Task.FromException<IReadOnlyList<OrganizationId>>(new InvalidOperationException("no database"));
        });
        CapturingLogger log = new();
        StoragePendingObjectSweeper sweeper = new(
            Substitute.For<IStorageObjectDeletionQueue>(), organizations, Substitute.For<IStoredObjectClient>(), time, TimeSpan.FromHours(1), 100, log);
        using CancellationTokenSource stop = new();

        Task run = new StoragePendingSweepWorker(sweeper, time).RunAsync(stop.Token);
        Assert.Equal(0, passes);

        for (int pass = 0; pass < 2; pass++)
        {
            time.Advance(StoragePendingSweepWorker.Interval);
            Assert.True(await listed.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true));
        }

        await stop.CancelAsync().ConfigureAwait(true);
        await run.ConfigureAwait(true);
        Assert.Equal(2, log.Entries.Count);
        Assert.All(log.Entries, static line => Assert.Contains("Storage pending sweep failed (scope pass).", line, StringComparison.Ordinal));
    }
}
