// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Persistence;
using Nx.Domain.Identifiers;
using Nx.Domain.Push;
using Nx.FCM.Delivery;
using Nx.FCM.Payload;
using Nx.FCM.Providers;
using Xunit;

namespace Nx.FCM.Tests;

public sealed class PushOutcomeBatchingTests
{
    private static readonly OrganizationId s_organization = Samples.Organization;

    [Fact]
    public async Task ProcessOrganization_FullBatch_RecordsAllOutcomesInOneStoreCall()
    {
        PushDeviceRecord invalid = Samples.Device(PushProvider.Fcm, PushPlatform.Android, "dead");
        PushDeviceRecord accepted = Samples.Device(PushProvider.Fcm, PushPlatform.Android, "good");
        PushDeviceRecord retry = Samples.Device(PushProvider.Fcm, PushPlatform.Android, "slow");
        ScriptedSender sender = new(
            PushProvider.Fcm,
            d => d.Token switch
            {
                "good" => PushSendResult.Accepted(200),
                "dead" => new PushSendResult(PushDeviceOutcome.InvalidToken, 404, "unregistered"),
                _ => new PushSendResult(PushDeviceOutcome.Retry, 503, "http_503"),
            });

        List<PushJob> jobs = [];
        for (int i = 0; i < PushWorker.ClaimBatchSize; i++)
        {
            PushDeviceRecord[] devices = (i % 4) switch
            {
                0 => [],
                1 => [accepted],
                2 => [invalid],
                _ => [retry],
            };
            jobs.Add(new PushJob { Entry = Samples.Entry() with { Id = Guid.NewGuid() }, Devices = devices });
        }

        FakePushStore store = new();
        store.ClaimScript[s_organization.Value] = new Queue<IReadOnlyList<PushJob>>([jobs]);

        bool full = await NewWorker(store, sender).ProcessOrganizationAsync(s_organization, CancellationToken.None);

        Assert.True(full);
        Assert.Equal(1, store.RecordCalls);
        IReadOnlyList<PushJobOutcome> batch = Assert.Single(store.RecordedBatches);
        Assert.Equal(PushWorker.ClaimBatchSize, batch.Count);
        for (int i = 0; i < jobs.Count; i++)
        {
            PushJobOutcome outcome = batch.Single(o => o.OutboxId == jobs[i].Entry.Id);
            switch (i % 4)
            {
                case 0:
                    Assert.Equal(PushDeliveryState.NoDevice, outcome.State);
                    Assert.Equal("no_device", outcome.FailureCode);
                    break;
                case 1:
                    Assert.Equal(PushDeliveryState.Sent, outcome.State);
                    Assert.Equal(string.Empty, outcome.FailureCode);
                    break;
                case 2:
                    Assert.Equal(PushDeliveryState.NoDevice, outcome.State);
                    Assert.Equal("all_tokens_invalid", outcome.FailureCode);
                    Assert.Equal([invalid.Id], outcome.InvalidatedDeviceIds);
                    break;
                default:
                    Assert.Equal(PushDeliveryState.Pending, outcome.State);
                    Assert.Equal("retry", outcome.FailureCode);
                    _ = Assert.NotNull(outcome.DueAt);
                    break;
            }
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(PushWorker.ClaimBatchSize)]
    public async Task ProcessOrganization_CallCountIsIndependentOfBatchSize(int size)
    {
        FakePushStore store = new();
        store.ClaimScript[s_organization.Value] = new Queue<IReadOnlyList<PushJob>>([NoDeviceJobs(size)]);

        _ = await NewWorker(store, new ScriptedSender(PushProvider.Fcm, static _ => PushSendResult.Accepted(200))).ProcessOrganizationAsync(s_organization, CancellationToken.None);

        Assert.Equal(1, store.RecordCalls);
        Assert.Equal(size, store.RecordedBatches[0].Count);
    }

    [Fact]
    public async Task ProcessOrganization_TimedOutJob_IsNotRecorded_OthersAre()
    {
        PushDeviceRecord hang = Samples.Device(PushProvider.Fcm, PushPlatform.Android, "hang");
        PushJob hung = new() { Entry = Samples.Entry() with { Id = Guid.NewGuid() }, Devices = [hang] };
        PushJob sibling = new() { Entry = Samples.Entry() with { Id = Guid.NewGuid() }, Devices = [] };
        FakePushStore store = new();
        store.ClaimScript[s_organization.Value] = new Queue<IReadOnlyList<PushJob>>([[hung, sibling]]);
        HangingSender sender = new();

        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
        _ = await NewWorker(store, sender, TimeSpan.FromMilliseconds(100)).ProcessOrganizationAsync(s_organization, cts.Token);

        IReadOnlyList<PushJobOutcome> batch = Assert.Single(store.RecordedBatches);
        PushJobOutcome only = Assert.Single(batch);
        Assert.Equal(sibling.Entry.Id, only.OutboxId);
    }

    [Fact]
    public async Task ProcessOrganization_NoJobs_DoesNotCallRecord()
    {
        FakePushStore store = new();

        bool full = await NewWorker(store, new ScriptedSender(PushProvider.Fcm, static _ => PushSendResult.Accepted(200))).ProcessOrganizationAsync(s_organization, CancellationToken.None);

        Assert.False(full);
        Assert.Equal(0, store.RecordCalls);
    }

    [Fact]
    public void PushJobOutcome_Contains_NoMessageTextOrToken()
    {
        string[] names = [.. typeof(PushJobOutcome)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(static p => p.Name != "EqualityContract")
            .Select(static p => p.Name)
            .Order(StringComparer.Ordinal)];

        Assert.Equal(["DueAt", "FailureCode", "InvalidatedDeviceIds", "OutboxId", "State"], names);
    }

    private static IReadOnlyList<PushJob> NoDeviceJobs(int count)
    {
        List<PushJob> jobs = new(count);
        for (int i = 0; i < count; i++)
        {
            jobs.Add(new PushJob { Entry = Samples.Entry() with { Id = Guid.NewGuid() }, Devices = [] });
        }

        return jobs;
    }

    private static PushWorker NewWorker(FakePushStore store, IPushSender sender, TimeSpan? timeout = null)
    {
        PushDispatcher dispatcher = new(
            new Dictionary<PushProvider, IPushSender> { [sender.Provider] = sender },
            new SemaphoreSlim(8, 8),
            new FakeTimeProvider(DateTimeOffset.UnixEpoch),
            NullLogger.Instance);
        return new PushWorker(store, new NullListener(), dispatcher, new FakeTimeProvider(DateTimeOffset.UnixEpoch), NullLogger.Instance, timeout);
    }

    private sealed class HangingSender : IPushSender
    {
        public PushProvider Provider => PushProvider.Fcm;

        public async Task<PushSendResult> SendAsync(PushMessage message, PushDeviceRecord device, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
            return PushSendResult.Accepted(200);
        }
    }

    private sealed class NullListener : IPostgresNotificationListener
    {
        public Task RunAsync(IReadOnlyList<string> channels, Func<string, string, CancellationToken, Task> onNotification, Func<CancellationToken, Task> onConnected, CancellationToken ct)
            => Task.Delay(Timeout.Infinite, ct);
    }
}
