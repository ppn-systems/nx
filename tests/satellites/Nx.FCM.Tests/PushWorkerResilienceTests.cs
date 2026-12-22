// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Nx.Abstractions.Persistence;
using Nx.Domain.Chat;
using Nx.Domain.Identifiers;
using Nx.Domain.Push;
using Nx.FCM.Delivery;
using Nx.FCM.Payload;
using Nx.FCM.Providers;
using Xunit;

namespace Nx.FCM.Tests;

public sealed class PushWorkerResilienceTests
{
    private static readonly OrganizationId s_organizationA = new(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001"));
    private static readonly OrganizationId s_organizationB = new(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000002"));

    [Fact]
    public async Task Dispatch_ProviderHttpTimeout_SchedulesRetry_AndDoesNotThrow()
    {
        AsyncSender sender = new(static _ => throw new TaskCanceledException("timeout"));
        FakePushStore store = new();
        PushDeviceRecord device = Samples.Device(PushProvider.Fcm, PushPlatform.Android, "token");

        await new PushDispatcherHarness(store, sender).DispatchAsync(Samples.Entry(attempts: 1), device);

        (Guid id, DateTimeOffset dueAt) = Assert.Single(store.Retried);
        Assert.Equal(Samples.Entry().Id, id);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(10), dueAt);
        Assert.Empty(store.Failed);
        Assert.Empty(store.Sent);
    }

    [Fact]
    public async Task Dispatch_ShutdownCancellation_StillPropagates()
    {
        using CancellationTokenSource cts = new();
        AsyncSender sender = new(async ct =>
        {
            await cts.CancelAsync().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            return PushSendResult.Accepted(200);
        });
        FakePushStore store = new();
        PushDispatcher dispatcher = NewDispatcher(sender);
        PushJob job = new() { Entry = Samples.Entry(), Devices = [Samples.Device(PushProvider.Fcm, PushPlatform.Android, "token")] };

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dispatcher.DispatchAsync(job, cts.Token));
    }

    [Fact]
    public async Task Consumer_ClaimFaultsWithOperationCanceled_NextOrganizationStillProcessed()
    {
        TaskCompletionSource noDevice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakePushStore store = new() { ClaimFault = organization => organization == s_organizationA ? new TaskCanceledException("store timeout") : null };
        PushJob job = Job(s_organizationB, 1)[0];
        store.ClaimScript[s_organizationB.Value] = new Queue<IReadOnlyList<PushJob>>([[job]]);
        store.OnChanged = () =>
        {
            if (store.NoDevice.Count == 1)
            {
                _ = noDevice.TrySetResult();
            }
        };
        PushWorker worker = NewWorker(store, new BlockingListener());

        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
        worker.Enqueue(s_organizationA);
        worker.Enqueue(s_organizationB);
        Task run = worker.RunAsync(cts.Token);

        await noDevice.Task.WaitAsync(cts.Token).ConfigureAwait(true);
        Assert.False(run.IsCompleted);
        Assert.Equal(job.Entry.Id, store.NoDevice[0].Id);

        await cts.CancelAsync().ConfigureAwait(true);
        await run.ConfigureAwait(true);
    }

    [Fact]
    public async Task Consumer_FullBatchOrganization_YieldsToOtherOrganizationBetweenBatches()
    {
        FakePushStore store = new();
        store.ClaimScript[s_organizationA.Value] = new Queue<IReadOnlyList<PushJob>>(
        [
            Job(s_organizationA, PushWorker.ClaimBatchSize),
            Job(s_organizationA, PushWorker.ClaimBatchSize),
            Job(s_organizationA, 1),
        ]);
        store.ClaimScript[s_organizationB.Value] = new Queue<IReadOnlyList<PushJob>>([Job(s_organizationB, 1)]);
        TaskCompletionSource fourClaims = new(TaskCreationOptions.RunContinuationsAsynchronously);
        store.OnChanged = () =>
        {
            lock (store.ClaimedOrganizations)
            {
                if (store.ClaimedOrganizations.Count >= 4)
                {
                    _ = fourClaims.TrySetResult();
                }
            }
        };
        PushWorker worker = NewWorker(store, new BlockingListener());

        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
        worker.Enqueue(s_organizationA);
        worker.Enqueue(s_organizationB);
        Task run = worker.RunAsync(cts.Token);

        await fourClaims.Task.WaitAsync(cts.Token).ConfigureAwait(true);
        await cts.CancelAsync().ConfigureAwait(true);
        await run.ConfigureAwait(true);

        Assert.Equal([s_organizationA.Value, s_organizationB.Value, s_organizationA.Value, s_organizationA.Value], store.ClaimedOrganizations.GetRange(0, 4));
    }

    [Fact]
    public async Task ProcessOrganization_RecoversThenClaims_OncePerCall()
    {
        FakePushStore store = new();
        store.ClaimScript[s_organizationA.Value] = new Queue<IReadOnlyList<PushJob>>([Job(s_organizationA, PushWorker.ClaimBatchSize), Job(s_organizationA, 2)]);
        PushWorker worker = NewWorker(store, new BlockingListener());

        bool full = await worker.ProcessOrganizationAsync(s_organizationA, CancellationToken.None);

        Assert.True(full);
        Assert.Equal(["recover", "claim", "record"], store.Calls);
        Assert.Equal((PushWorker.StaleClaimAge, PushWorker.MaxJobAge), Assert.Single(store.Recovered));
        Assert.Equal(TimeSpan.FromHours(1), PushWorker.MaxJobAge);

        bool partial = await worker.ProcessOrganizationAsync(s_organizationA, CancellationToken.None);
        Assert.False(partial);
    }

    [Fact]
    public async Task ProcessOrganization_IdleOrganization_UsesExactlyTwoStoreCalls()
    {
        FakePushStore store = new();
        PushWorker worker = NewWorker(store, new BlockingListener());

        bool full = await worker.ProcessOrganizationAsync(s_organizationA, CancellationToken.None);

        Assert.False(full);
        Assert.Equal(["recover", "claim"], store.Calls);
    }

    [Fact]
    public async Task ProcessOrganization_DispatchPastDeadline_LeavesClaimAndCompletesTurn()
    {
        AsyncSender sender = new(static async ct =>
        {
            await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
            return PushSendResult.Accepted(200);
        });
        FakePushStore store = new();
        PushJob job = new() { Entry = Samples.Entry(), Devices = [Samples.Device(PushProvider.Fcm, PushPlatform.Android, "token")] };
        store.ClaimScript[Samples.Organization.Value] = new Queue<IReadOnlyList<PushJob>>([[job]]);
        PushWorker worker = new(
            store,
            new BlockingListener(),
            NewDispatcher(sender),
            new FakeTimeProvider(DateTimeOffset.UnixEpoch),
            NullLogger.Instance,
            TimeSpan.FromMilliseconds(100));

        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
        _ = await worker.ProcessOrganizationAsync(Samples.Organization, cts.Token);

        Assert.Empty(store.Sent);
        Assert.Empty(store.Failed);
        Assert.Empty(store.NoDevice);
        Assert.Empty(store.Retried);
    }

    [Fact]
    public void DispatchDeadline_IsAtMostHalfOfStaleClaimAge()
        => Assert.True(PushWorker.JobDispatchTimeout * 2 <= PushWorker.StaleClaimAge);

    [Fact]
    public async Task RunAsync_ListenerEndsUnexpectedly_StopsOtherComponentsAndThrows()
    {
        PushWorker worker = NewWorker(new FakePushStore(), new ImmediateListener());

        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
        Task run = worker.RunAsync(cts.Token);

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => run.WaitAsync(cts.Token));
    }

    private static IReadOnlyList<PushJob> Job(OrganizationId organization, int count)
    {
        List<PushJob> jobs = new(count);
        for (int i = 0; i < count; i++)
        {
            NotificationOutboxEntry entry = Samples.Entry() with { OrganizationId = organization, Id = Guid.NewGuid() };
            jobs.Add(new PushJob { Entry = entry, Devices = [] });
        }

        return jobs;
    }

    private static PushDispatcher NewDispatcher(IPushSender sender)
        => new(
            new Dictionary<PushProvider, IPushSender> { [sender.Provider] = sender },
            new SemaphoreSlim(8, 8),
            new FakeTimeProvider(DateTimeOffset.UnixEpoch),
            NullLogger.Instance);

    private static PushWorker NewWorker(FakePushStore store, IPostgresNotificationListener listener)
        => new(
            store,
            listener,
            NewDispatcher(new AsyncSender(static _ => Task.FromResult(PushSendResult.Accepted(200)))),
            new FakeTimeProvider(DateTimeOffset.UnixEpoch),
            NullLogger.Instance);

    private sealed class BlockingListener : IPostgresNotificationListener
    {
        public Task RunAsync(IReadOnlyList<string> channels, Func<string, string, CancellationToken, Task> onNotification, Func<CancellationToken, Task> onConnected, CancellationToken ct)
            => Task.Delay(Timeout.Infinite, ct);
    }

    private sealed class ImmediateListener : IPostgresNotificationListener
    {
        public Task RunAsync(IReadOnlyList<string> channels, Func<string, string, CancellationToken, Task> onNotification, Func<CancellationToken, Task> onConnected, CancellationToken ct)
            => Task.CompletedTask;
    }

    private sealed class AsyncSender : IPushSender
    {
        private readonly Func<CancellationToken, Task<PushSendResult>> _send;

        public AsyncSender(Func<CancellationToken, Task<PushSendResult>> send) => _send = send;

        public PushProvider Provider => PushProvider.Fcm;

        public Task<PushSendResult> SendAsync(PushMessage message, PushDeviceRecord device, CancellationToken ct) => _send(ct);
    }
}
