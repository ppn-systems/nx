// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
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
    public async Task Dispatch_CutSendWithNoAnswer_Propagates()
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

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dispatcher.DispatchAsync(job, new SemaphoreSlim(8, 8), CancellationToken.None, cts.Token));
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
        // One consumer, so the claim order shows the queue order.
        PushWorker worker = NewWorker(store, new BlockingListener(), maxParallelOrganizations: 1);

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
    public async Task ProcessOrganization_RecoversWithItsClaim_OncePerCall()
    {
        FakePushStore store = new();
        store.ClaimScript[s_organizationA.Value] = new Queue<IReadOnlyList<PushJob>>([Job(s_organizationA, PushWorker.ClaimBatchSize), Job(s_organizationA, 2)]);
        PushWorker worker = NewWorker(store, new BlockingListener());

        bool full = await worker.ProcessOrganizationAsync(s_organizationA, CancellationToken.None);

        Assert.True(full);
        Assert.Equal(["claim", "record"], store.Calls);
        Assert.Equal((PushWorker.StaleClaimAge, PushWorker.MaxJobAge), Assert.Single(store.Recovered));
        Assert.Equal(TimeSpan.FromHours(1), PushWorker.MaxJobAge);

        bool partial = await worker.ProcessOrganizationAsync(s_organizationA, CancellationToken.None);
        Assert.False(partial);
    }

    [Fact]
    public async Task ProcessOrganization_IdleOrganization_UsesExactlyOneStoreCall()
    {
        FakePushStore store = new();
        PushWorker worker = NewWorker(store, new BlockingListener());

        bool full = await worker.ProcessOrganizationAsync(s_organizationA, CancellationToken.None);

        Assert.False(full);
        Assert.Equal(["claim"], store.Calls);
    }

    [Fact]
    public async Task ProcessOrganization_JobsExpiredByTheClaim_AreLogged()
    {
        FakePushStore store = new() { ExpireResult = 3 };
        CapturingLogger logger = new();
        PushWorker worker = new(store, new BlockingListener(), NewDispatcher(new AsyncSender(static _ => Task.FromResult(PushSendResult.Accepted(200)))), new FakeTimeProvider(DateTimeOffset.UnixEpoch), logger);

        _ = await worker.ProcessOrganizationAsync(s_organizationA, CancellationToken.None);

        Assert.Contains(logger.Lines, static line => line.Contains('3', StringComparison.Ordinal) && line.Contains("xpired", StringComparison.Ordinal));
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
    public async Task Stop_InTheMiddleOfABatch_RecordsTheDeliveredPushes_AndRequeuesTheUnsentOnes()
    {
        TaskCompletionSource allHung = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int hung = 0;
        ConcurrentQueue<string> sent = new();
        AsyncSender sender = new(async (device, ct) =>
        {
            sent.Enqueue(device.Token);
            if (device.Token.StartsWith("hung", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref hung) == PushWorker.MaxSendsPerOrganization)
                {
                    _ = allHung.TrySetResult();
                }

                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
            }

            return PushSendResult.Accepted(200);
        });

        // One delivered job, one with a delivered and a hung device, enough hung ones to fill the gate, and one that waits for it.
        List<PushJob> jobs = [Job(Samples.Organization, 1, "fine")[0]];
        PushJob partly = Job(Samples.Organization, 1, "fine-too")[0];
        jobs.Add(partly with { Devices = [partly.Devices[0], Samples.Device(PushProvider.Fcm, PushPlatform.Android, "hung-0")] });
        jobs.AddRange(Job(Samples.Organization, PushWorker.MaxSendsPerOrganization - 1, "hung"));
        jobs.Add(Job(Samples.Organization, 1, "unsent")[0]);
        FakePushStore store = new();
        store.ClaimScript[Samples.Organization.Value] = new Queue<IReadOnlyList<PushJob>>([jobs]);
        FakeTimeProvider time = new(DateTimeOffset.UnixEpoch);
        PushWorker worker = new(store, new BlockingListener(), NewDispatcher(sender), time, NullLogger.Instance);

        using CancellationTokenSource stop = new();
        Task pass = worker.ProcessOrganizationAsync(Samples.Organization, stop.Token);
        await allHung.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        await stop.CancelAsync().ConfigureAwait(true);
        time.Advance(PushWorker.DrainTime - TimeSpan.FromSeconds(1));
        Assert.False(pass.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(1));
        await pass.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.Equal([jobs[0].Entry.Id, partly.Entry.Id], store.Sent);
        (Guid id, DateTimeOffset dueAt) = Assert.Single(store.Retried);
        Assert.Equal(jobs[^1].Entry.Id, id);
        Assert.Equal(DateTimeOffset.UnixEpoch, dueAt);
        Assert.Empty(store.Failed);
        Assert.DoesNotContain("unsent", sent);
    }

    [Fact]
    public async Task Stop_BeforeTheClaim_ClaimsNothing()
    {
        FakePushStore store = new();
        PushWorker worker = NewWorker(store, new BlockingListener());
        using CancellationTokenSource stop = new();
        await stop.CancelAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => worker.ProcessOrganizationAsync(s_organizationA, stop.Token)).ConfigureAwait(true);

        Assert.DoesNotContain("claim", store.Calls);
    }

    [Fact]
    public async Task Stop_ThenASendSucceeds_TheFreedSlotStartsNoQueuedSend()
    {
        TaskCompletionSource<PushSendResult> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ConcurrentQueue<string> sent = new();
        AsyncSender sender = new((device, ct) =>
        {
            sent.Enqueue(device.Token);
            return answer.Task.WaitAsync(ct);
        });
        List<PushJob> jobs = [.. Job(Samples.Organization, PushWorker.MaxSendsPerOrganization, "held"), Job(Samples.Organization, 1, "queued")[0]];
        FakePushStore store = new();
        store.ClaimScript[Samples.Organization.Value] = new Queue<IReadOnlyList<PushJob>>([jobs]);
        PushWorker worker = new(store, new BlockingListener(), NewDispatcher(sender), new FakeTimeProvider(DateTimeOffset.UnixEpoch), NullLogger.Instance);

        using CancellationTokenSource stop = new();
        Task pass = worker.ProcessOrganizationAsync(Samples.Organization, stop.Token);
        await stop.CancelAsync().ConfigureAwait(true);
        answer.SetResult(PushSendResult.Accepted(200));
        await pass.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.DoesNotContain("queued", sent);
        Assert.Equal(PushWorker.MaxSendsPerOrganization, store.Sent.Count);
        Assert.Equal(jobs[^1].Entry.Id, Assert.Single(store.Retried).Id);
    }

    [Fact]
    public async Task Dispatch_StoppedAndDrainedBeforeAnySend_GoesBackToPending()
    {
        using CancellationTokenSource stop = new();
        await stop.CancelAsync().ConfigureAwait(true);
        PushJob job = new() { Entry = Samples.Entry(), Devices = [Samples.Device(PushProvider.Fcm, PushPlatform.Android, "token")] };
        using SemaphoreSlim gate = new(1, 1);

        PushJobOutcome outcome = await NewDispatcher(new AsyncSender(static _ => Task.FromResult(PushSendResult.Accepted(200))))
            .DispatchAsync(job, gate, stop.Token, stop.Token).ConfigureAwait(true);

        Assert.Equal(PushDeliveryState.Pending, outcome.State);
        Assert.Equal(DateTimeOffset.UnixEpoch, outcome.DueAt);
    }

    [Fact]
    public async Task Dispatch_RetryAnswerAndAnUnsentDevice_KeepsTheProvidersDelay()
    {
        TaskCompletionSource<PushSendResult> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        AsyncSender sender = new(answer.Task.WaitAsync);
        PushJob job = new()
        {
            Entry = Samples.Entry(),
            Devices = [Samples.Device(PushProvider.Fcm, PushPlatform.Android, "a"), Samples.Device(PushProvider.Fcm, PushPlatform.Android, "b")],
        };
        using SemaphoreSlim gate = new(1, 1);
        using CancellationTokenSource stop = new();

        Task<PushJobOutcome> dispatch = NewDispatcher(sender).DispatchAsync(job, gate, stop.Token, CancellationToken.None);
        await stop.CancelAsync().ConfigureAwait(true);
        answer.SetResult(new PushSendResult(PushDeviceOutcome.Retry, 429, "throttled", TimeSpan.FromSeconds(90)));
        PushJobOutcome outcome = await dispatch.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.Equal(PushDeliveryState.Pending, outcome.State);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(90), outcome.DueAt);
    }

    [Fact]
    public async Task Record_HasItsLimitOnlyOnceStopped_AndALostBatchIsLoggedByType()
    {
        CancellationToken writing = default;
        TaskCompletionSource began = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakePushStore store = new()
        {
            RecordHold = ct =>
            {
                writing = ct;
                _ = began.TrySetResult();
                return Task.Delay(Timeout.Infinite, ct);
            },
        };
        store.ClaimScript[s_organizationA.Value] = new Queue<IReadOnlyList<PushJob>>([Job(s_organizationA, 1)]);
        FakeTimeProvider time = new(DateTimeOffset.UnixEpoch);
        CapturingLogger logger = new();
        PushWorker worker = new(store, new BlockingListener(), NewDispatcher(new AsyncSender(static _ => Task.FromResult(PushSendResult.Accepted(200)))), time, logger);
        using CancellationTokenSource stop = new();

        Task pass = worker.ProcessOrganizationAsync(s_organizationA, stop.Token);
        await began.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        time.Advance(PushWorker.RecordLimit * 10);
        Assert.False(writing.IsCancellationRequested);

        await stop.CancelAsync().ConfigureAwait(true);
        time.Advance(PushWorker.RecordLimit);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pass.WaitAsync(TimeSpan.FromSeconds(10))).ConfigureAwait(true);
        Assert.Contains(logger.Lines, static l => l.Contains("lost during a stop (TaskCanceledException)", StringComparison.Ordinal));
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

    [Fact]
    public async Task Consumer_BlockedOrganization_DoesNotDelayAnother_AndNeverRunsTwiceAtOnce()
    {
        TaskCompletionSource<IReadOnlyList<PushJob>> held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource otherDone = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource secondPass = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakePushStore store = new() { ClaimHold = organization => organization == s_organizationA && !held.Task.IsCompleted ? held.Task : null };
        store.ClaimScript[s_organizationB.Value] = new Queue<IReadOnlyList<PushJob>>([Job(s_organizationB, 1), Job(s_organizationB, 1)]);
        PushWorker worker = NewWorker(store, new BlockingListener());
        int claimsOfA = 0;
        store.OnChanged = () =>
        {
            lock (store.ClaimedOrganizations)
            {
                claimsOfA = store.ClaimedOrganizations.FindAll(static id => id == s_organizationA.Value).Count;
                if (claimsOfA == 2)
                {
                    _ = secondPass.TrySetResult();
                }

                if (store.NoDevice.Count == 2)
                {
                    _ = otherDone.TrySetResult();
                }
            }
        };

        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
        worker.Enqueue(s_organizationA);
        worker.Enqueue(s_organizationB);
        Task run = worker.RunAsync(cts.Token);

        // Signalled again while its pass is blocked: no second pass may start. B's later turn is the positive control.
        await store.UntilAsync(() => Claims(store, s_organizationB) == 1, cts.Token).ConfigureAwait(true);
        worker.Enqueue(s_organizationA);
        worker.Enqueue(s_organizationB);
        await otherDone.Task.WaitAsync(cts.Token).ConfigureAwait(true);
        Assert.Equal(1, Claims(store, s_organizationA));

        held.SetResult([]);
        await secondPass.Task.WaitAsync(cts.Token).ConfigureAwait(true);
        await cts.CancelAsync().ConfigureAwait(true);
        await run.ConfigureAwait(true);
        Assert.Equal(2, claimsOfA);
    }

    [Fact]
    public async Task Consumer_ManyBlockedOrganizations_RunsAtMostTheBound()
    {
        TaskCompletionSource<IReadOnlyList<PushJob>> held = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakePushStore store = new() { ClaimHold = _ => held.Task };
        PushWorker worker = NewWorker(store, new BlockingListener(), maxParallelOrganizations: 2);
        OrganizationId third = new(Guid.Parse("cccccccc-0000-0000-0000-000000000003"));

        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
        worker.Enqueue(s_organizationA);
        worker.Enqueue(s_organizationB);
        worker.Enqueue(third);
        Task run = worker.RunAsync(cts.Token);

        await store.UntilAsync(() => Claims(store, s_organizationA) + Claims(store, s_organizationB) == 2, cts.Token).ConfigureAwait(true);
        Assert.Equal(0, Claims(store, third));

        held.SetResult([]);
        await store.UntilAsync(() => Claims(store, third) == 1, cts.Token).ConfigureAwait(true);
        await cts.CancelAsync().ConfigureAwait(true);
        await run.ConfigureAwait(true);
    }

    [Fact]
    public async Task Consumer_HungSendsOfOneOrganization_LeaveSendSlotsForAnother()
    {
        TaskCompletionSource otherSent = new(TaskCreationOptions.RunContinuationsAsynchronously);
        AsyncSender sender = new(async (device, ct) =>
        {
            if (device.Token == "hung")
            {
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
            }

            return PushSendResult.Accepted(200);
        });
        FakePushStore store = new();
        store.ClaimScript[s_organizationA.Value] = new Queue<IReadOnlyList<PushJob>>([Job(s_organizationA, PushWorker.ClaimBatchSize, "hung")]);
        store.ClaimScript[s_organizationB.Value] = new Queue<IReadOnlyList<PushJob>>([Job(s_organizationB, 1, "fine")]);
        store.OnChanged = () =>
        {
            if (store.Sent.Count == 1)
            {
                _ = otherSent.TrySetResult();
            }
        };
        FakeTimeProvider time = new(DateTimeOffset.UnixEpoch);
        PushWorker worker = new(store, new BlockingListener(), NewDispatcher(sender), time, NullLogger.Instance);

        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
        worker.Enqueue(s_organizationA);
        worker.Enqueue(s_organizationB);
        Task run = worker.RunAsync(cts.Token);

        await otherSent.Task.WaitAsync(cts.Token).ConfigureAwait(true);
        await cts.CancelAsync().ConfigureAwait(true);
        time.Advance(PushWorker.DrainTime);
        await run.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
    }

    [Fact]
    public async Task Consumer_SeveralBusyOrganizations_ClaimNoMoreThanAHundredJobsAtOnce_AndSendEveryJobOnce()
    {
        const int JobsPerOrganization = 100;
        const int Total = JobsPerOrganization * PushWorker.MaxParallelOrganizations;
        ConcurrentDictionary<string, int> sends = new();
        TaskCompletionSource provider = new(TaskCreationOptions.RunContinuationsAsynchronously);
        AsyncSender sender = new(async (device, ct) =>
        {
            _ = sends.AddOrUpdate(device.Token, 1, static (_, count) => count + 1);
            await provider.Task.WaitAsync(ct).ConfigureAwait(false);
            return PushSendResult.Accepted(200);
        });
        FakePushStore store = new();
        List<OrganizationId> organizations = [];
        for (int i = 0; i < PushWorker.MaxParallelOrganizations; i++)
        {
            OrganizationId organization = new(Guid.NewGuid());
            organizations.Add(organization);
            Queue<PushJob> backlog = new();
            for (int j = 0; j < JobsPerOrganization; j++)
            {
                backlog.Enqueue(Job(organization, 1, $"{i}-{j}")[0]);
            }

            store.Backlog[organization.Value] = backlog;
        }

        PushWorker worker = new(
            store,
            new BlockingListener(),
            NewDispatcher(sender),
            new FakeTimeProvider(DateTimeOffset.UnixEpoch),
            NullLogger.Instance);

        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(30));
        foreach (OrganizationId organization in organizations)
        {
            worker.Enqueue(organization);
        }

        Task run = worker.RunAsync(cts.Token);

        // While the provider answers nobody, every organization has a pass open. Each job's deadline runs from its claim,
        // so what they hold together is what the send slots must get through before a deadline.
        int[] left = [];
        while (left.Length == 0 || left.Contains(JobsPerOrganization))
        {
            await Task.Delay(10, cts.Token).ConfigureAwait(true);
            lock (store.ClaimedOrganizations)
            {
                left = [.. store.Backlog.Values.Select(static backlog => backlog.Count)];
            }
        }

        Assert.InRange(Total - left.Sum(), 1, 100);
        provider.SetResult();

        // A pass records its batch once every job of it was sent or abandoned at the deadline.
        int passes = PushWorker.MaxParallelOrganizations * (int)Math.Ceiling((double)JobsPerOrganization / PushWorker.ClaimBatchSize);
        await store.UntilAsync(() => RecordedPasses(store) == passes, cts.Token).ConfigureAwait(true);
        await cts.CancelAsync().ConfigureAwait(true);
        await run.ConfigureAwait(true);

        Assert.Equal(Total, store.Sent.Distinct().Count());
        Assert.Equal(Total, store.Sent.Count);
        Assert.All(sends.Values, static count => Assert.Equal(1, count));
    }

    private static int RecordedPasses(FakePushStore store)
    {
        lock (store.ClaimedOrganizations)
        {
            return store.RecordCalls;
        }
    }

    [Fact]
    public async Task Listener_PayloadIsTheOrganizationId_QueuesThatOrganization()
    {
        TaskCompletionSource claimed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        FakePushStore store = new();
        store.OnChanged = () =>
        {
            if (Claims(store, s_organizationB) == 1)
            {
                _ = claimed.TrySetResult();
            }
        };
        PushWorker worker = NewWorker(store, new NotifyingListener(s_organizationB.Value.ToString("D")));

        using CancellationTokenSource cts = new(TimeSpan.FromSeconds(10));
        Task run = worker.RunAsync(cts.Token);

        await claimed.Task.WaitAsync(cts.Token).ConfigureAwait(true);
        await cts.CancelAsync().ConfigureAwait(true);
        await run.ConfigureAwait(true);
    }

    private static int Claims(FakePushStore store, OrganizationId organization)
    {
        lock (store.ClaimedOrganizations)
        {
            return store.ClaimedOrganizations.FindAll(id => id == organization.Value).Count;
        }
    }

    private static IReadOnlyList<PushJob> Job(OrganizationId organization, int count, string? deviceToken = null)
    {
        List<PushJob> jobs = new(count);
        for (int i = 0; i < count; i++)
        {
            NotificationOutboxEntry entry = Samples.Entry() with { OrganizationId = organization, Id = Guid.NewGuid() };
            jobs.Add(new PushJob { Entry = entry, Devices = deviceToken is null ? [] : [Samples.Device(PushProvider.Fcm, PushPlatform.Android, deviceToken)] });
        }

        return jobs;
    }

    private static PushDispatcher NewDispatcher(IPushSender sender)
        => new(
            new Dictionary<PushProvider, IPushSender> { [PushProvider.Fcm] = sender },
            new SemaphoreSlim(8, 8),
            new FakeTimeProvider(DateTimeOffset.UnixEpoch),
            NullLogger.Instance);

    private static PushWorker NewWorker(FakePushStore store, IPostgresNotificationListener listener, int maxParallelOrganizations = PushWorker.MaxParallelOrganizations)
        => new(
            store,
            listener,
            NewDispatcher(new AsyncSender(static _ => Task.FromResult(PushSendResult.Accepted(200)))),
            new FakeTimeProvider(DateTimeOffset.UnixEpoch),
            NullLogger.Instance,
            maxParallelOrganizations: maxParallelOrganizations);

    private sealed class NotifyingListener : IPostgresNotificationListener
    {
        private readonly string _payload;

        public NotifyingListener(string payload) => _payload = payload;

        public async Task RunAsync(IReadOnlyList<string> channels, Func<string, string, CancellationToken, Task> onNotification, Func<CancellationToken, Task> onConnected, CancellationToken ct)
        {
            await onNotification(PushWorker.ChannelName, _payload, ct).ConfigureAwait(false);
            await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
        }
    }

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
        private readonly Func<PushDeviceRecord, CancellationToken, Task<PushSendResult>> _send;

        public AsyncSender(Func<CancellationToken, Task<PushSendResult>> send) => _send = (_, ct) => send(ct);

        public AsyncSender(Func<PushDeviceRecord, CancellationToken, Task<PushSendResult>> send) => _send = send;

        public Task<PushSendResult> SendAsync(PushMessage message, PushDeviceRecord device, CancellationToken ct) => _send(device, ct);
    }
}
