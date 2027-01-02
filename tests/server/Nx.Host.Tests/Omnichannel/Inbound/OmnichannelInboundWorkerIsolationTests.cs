// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Omnichannel.Contacts;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Identity;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Host.Omnichannel;
using Nx.Host.Tests.Realtime;
using Nx.Infrastructure.Omnichannel;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Inbound;

/// <summary>Ordering, serialisation and failure behaviour of <see cref="OmnichannelInboundWorker"/> (no database).</summary>
public sealed class OmnichannelInboundWorkerIsolationTests
{
    private static readonly IReadOnlyList<InboundEventRecord> s_empty = [];

    private readonly OrganizationId _organizationA = OrganizationId.NewVersion7();
    private readonly OrganizationId _organizationB = OrganizationId.NewVersion7();
    private readonly IOrganizationDirectory _organizations = Substitute.For<IOrganizationDirectory>();
    private readonly IInboundEventStore _events = Substitute.For<IInboundEventStore>();
    private readonly FakeTimeProvider _time = new();
    private readonly RecordingLogger _logger = new();

    [Fact]
    public async Task ProcessOrganization_EventsOfOneBatch_AreProcessedInClaimOrder()
    {
        InboundEventRecord e1 = Event();
        InboundEventRecord e2 = Event();
        InboundEventRecord e3 = Event();
        _ = this._events.ClaimInboundEventsAsync(this._organizationA, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<InboundEventRecord>>([e1, e2, e3]), Task.FromResult(s_empty));

        using OmnichannelInboundWorker worker = this.CreateWorker();
        int created = await worker.ProcessOrganizationAsync(this._organizationA, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(0, created);
        Received.InOrder(() =>
        {
            _ = this._events.DeadLetterInboundEventAsync(this._organizationA, e1.Id, Arg.Any<string>(), Arg.Any<CancellationToken>());
            _ = this._events.DeadLetterInboundEventAsync(this._organizationA, e2.Id, Arg.Any<string>(), Arg.Any<CancellationToken>());
            _ = this._events.DeadLetterInboundEventAsync(this._organizationA, e3.Id, Arg.Any<string>(), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task ProcessOrganization_TwoCallsForTheSameOrganization_DoNotOverlap()
    {
        TaskCompletionSource<IReadOnlyList<InboundEventRecord>> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int inFlight = 0;
        int max = 0;
        int calls = 0;
        async Task<IReadOnlyList<InboundEventRecord>> Claim()
        {
            {
                int now = Interlocked.Increment(ref inFlight);
                int seen;
                while (now > (seen = Volatile.Read(ref max)) && Interlocked.CompareExchange(ref max, now, seen) != seen)
                {
                }

                try
                {
                    if (Interlocked.Increment(ref calls) == 1)
                    {
                        started.SetResult();
                        return await first.Task.ConfigureAwait(false);
                    }

                    return s_empty;
                }
                finally
                {
                    _ = Interlocked.Decrement(ref inFlight);
                }
            }
        }

        _ = this._events.ClaimInboundEventsAsync(this._organizationA, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(_ => Claim());

        using OmnichannelInboundWorker worker = this.CreateWorker();
        Task<int> one = worker.ProcessOrganizationAsync(this._organizationA, CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        Task<int> two = worker.ProcessOrganizationAsync(this._organizationA, CancellationToken.None);

        _ = await this._events.Received(1).ClaimInboundEventsAsync(this._organizationA, Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        first.SetResult(s_empty);
        _ = await one.ConfigureAwait(true);
        _ = await two.ConfigureAwait(true);

        Assert.Equal(1, Volatile.Read(ref max));
    }

    [Fact]
    public async Task ProcessOrganization_StoreThrowsMidBatch_StopsTheBatchAndPropagates()
    {
        InboundEventRecord e1 = Event();
        InboundEventRecord e2 = Event();
        InboundEventRecord e3 = Event();
        _ = this._events.ClaimInboundEventsAsync(this._organizationA, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<InboundEventRecord>>([e1, e2, e3]), Task.FromResult(s_empty));
        _ = this._events.DeadLetterInboundEventAsync(this._organizationA, e2.Id, Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException());

        using OmnichannelInboundWorker worker = this.CreateWorker();

        _ = await Assert.ThrowsAsync<TimeoutException>(() => worker.ProcessOrganizationAsync(this._organizationA, CancellationToken.None)).ConfigureAwait(true);
        await this._events.DidNotReceive().DeadLetterInboundEventAsync(this._organizationA, e3.Id, Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Sweep_AllOrganizations_AreProcessed_AndTheSweepReturnsAfterTheLastOne()
    {
        InboundEventRecord ea = Event();
        InboundEventRecord eb = Event();
        _ = this._organizations.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<OrganizationId>>([this._organizationA, this._organizationB]));
        _ = this._events.ClaimInboundEventsAsync(this._organizationA, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<InboundEventRecord>>([ea]), Task.FromResult(s_empty));
        _ = this._events.ClaimInboundEventsAsync(this._organizationB, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<InboundEventRecord>>([eb]), Task.FromResult(s_empty));

        using OmnichannelInboundWorker worker = this.CreateWorker();
        await worker.SweepAsync(CancellationToken.None).ConfigureAwait(true);

        await this._events.Received(1).DeadLetterInboundEventAsync(this._organizationA, ea.Id, Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._events.Received(1).DeadLetterInboundEventAsync(this._organizationB, eb.Id, Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task ProcessOrganization_OrganizationBRuns_WhileOrganizationAIsBlocked()
    {
        InboundEventRecord eb = Event();
        TaskCompletionSource<IReadOnlyList<InboundEventRecord>> blockA = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource startedA = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = this._events.ClaimInboundEventsAsync(this._organizationA, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _ = startedA.TrySetResult();
                return blockA.Task;
            });
        _ = this._events.ClaimInboundEventsAsync(this._organizationB, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<InboundEventRecord>>([eb]), Task.FromResult(s_empty));

        using OmnichannelInboundWorker worker = this.CreateWorker();
        Task<int> a = worker.ProcessOrganizationAsync(this._organizationA, CancellationToken.None);
        await startedA.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        _ = await worker.ProcessOrganizationAsync(this._organizationB, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.False(a.IsCompleted);
        await this._events.Received(1).DeadLetterInboundEventAsync(this._organizationB, eb.Id, Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        blockA.SetResult(s_empty);
        _ = await a.ConfigureAwait(true);
    }

    [Fact]
    public async Task Sweep_OrganizationAClaimThrows_StillProcessesOrganizationB_AndLogsA()
    {
        InboundEventRecord eb = Event();
        _ = this._organizations.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<OrganizationId>>([this._organizationA, this._organizationB]));
        _ = this._events.ClaimInboundEventsAsync(this._organizationA, Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException());
        _ = this._events.ClaimInboundEventsAsync(this._organizationB, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<InboundEventRecord>>([eb]), Task.FromResult(s_empty));

        using OmnichannelInboundWorker worker = this.CreateWorker();
        await worker.SweepAsync(CancellationToken.None).ConfigureAwait(true);

        await this._events.Received(1).DeadLetterInboundEventAsync(this._organizationB, eb.Id, Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        LogEntry entry = Assert.Single(this._logger.Entries, e => e.EventId.Id == 3107);
        Assert.Contains(this._organizationA.Value.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(TimeoutException), entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(this._organizationB.Value.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.Null(entry.Exception);
    }

    [Fact]
    public async Task Sweep_ExceptionMessageText_NeverReachesTheLog()
    {
        _ = this._organizations.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<OrganizationId>>([this._organizationA]));
        _ = this._events.ClaimInboundEventsAsync(this._organizationA, Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("secret customer text"));

        using OmnichannelInboundWorker worker = this.CreateWorker();
        await worker.SweepAsync(CancellationToken.None).ConfigureAwait(true);

        Assert.DoesNotContain(this._logger.Entries, e => e.Message.Contains("secret customer text", StringComparison.Ordinal));
        Assert.DoesNotContain(this._logger.Entries, e => e.EventId.Id == 3107 && e.Exception is not null);
        Assert.Contains(this._logger.Entries, e => e.EventId.Id == 3107);
    }

    [Fact]
    public async Task Sweep_MoreOrganizationsThanTheBound_NeverRunsMoreThanMaxParallelOrganizationsAtOnce()
    {
        int count = OmnichannelInboundWorker.MaxParallelOrganizations + 2;
        OrganizationId[] organizations = [.. Enumerable.Range(0, count).Select(_ => OrganizationId.NewVersion7())];
        _ = this._organizations.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<OrganizationId>>(organizations));
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource boundReached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int inFlight = 0;
        int max = 0;
        async Task<IReadOnlyList<InboundEventRecord>> Claim()
        {
            int now = Interlocked.Increment(ref inFlight);
            int seen;
            while (now > (seen = Volatile.Read(ref max)) && Interlocked.CompareExchange(ref max, now, seen) != seen)
            {
            }

            if (now == OmnichannelInboundWorker.MaxParallelOrganizations)
            {
                _ = boundReached.TrySetResult();
            }

            try
            {
                await release.Task.ConfigureAwait(false);
                return s_empty;
            }
            finally
            {
                _ = Interlocked.Decrement(ref inFlight);
            }
        }

        _ = this._events.ClaimInboundEventsAsync(Arg.Any<OrganizationId>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(_ => Claim());

        using OmnichannelInboundWorker worker = this.CreateWorker();
        Task sweep = worker.SweepAsync(CancellationToken.None);
        await boundReached.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        Assert.Equal(OmnichannelInboundWorker.MaxParallelOrganizations, Volatile.Read(ref inFlight));
        release.SetResult();
        await sweep.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Assert.Equal(OmnichannelInboundWorker.MaxParallelOrganizations, Volatile.Read(ref max));
        foreach (OrganizationId organization in organizations)
        {
            _ = await this._events.Received(1).ClaimInboundEventsAsync(organization, Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task Sweep_DeadLetterCount_IsQueriedAtMostOncePerFiveMinutesPerOrganization()
    {
        _ = this._organizations.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<OrganizationId>>([this._organizationA, this._organizationB]));
        _ = this._events.ClaimInboundEventsAsync(Arg.Any<OrganizationId>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(s_empty));
        _ = this._events.CountDeadLetteredInboundEventsAsync(this._organizationA, Arg.Any<CancellationToken>()).ThrowsAsync(new TimeoutException());

        using OmnichannelInboundWorker worker = this.CreateWorker();
        await worker.SweepAsync(CancellationToken.None).ConfigureAwait(true);
        await worker.SweepAsync(CancellationToken.None).ConfigureAwait(true);

        _ = await this._events.Received(1).CountDeadLetteredInboundEventsAsync(this._organizationA, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await this._events.Received(1).CountDeadLetteredInboundEventsAsync(this._organizationB, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = Assert.Single(this._logger.Entries, e => e.EventId.Id == 3103);

        this._time.Advance(TimeSpan.FromMinutes(5));
        await worker.SweepAsync(CancellationToken.None).ConfigureAwait(true);

        _ = await this._events.Received(2).CountDeadLetteredInboundEventsAsync(this._organizationA, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await this._events.Received(2).CountDeadLetteredInboundEventsAsync(this._organizationB, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Notification_ReturnsImmediately_AndAnotherOrganizationsNotificationIsStillProcessed()
    {
        TaskCompletionSource<IReadOnlyList<InboundEventRecord>> blockA = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource startedA = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource startedB = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = this._events.ClaimInboundEventsAsync(this._organizationA, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _ = startedA.TrySetResult();
                return blockA.Task;
            });
        _ = this._events.ClaimInboundEventsAsync(this._organizationB, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _ = startedB.TrySetResult();
                return Task.FromResult(s_empty);
            });
        CapturingListener listener = new();
        using CancellationTokenSource cts = new();
        using OmnichannelInboundWorker worker = this.CreateWorker(listener);
        Task running = worker.RunAsync(cts.Token);
        await listener.Ready.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        Task first = listener.OnNotification!("nx_omni_inbound", $"{this._organizationA.Value}:x", cts.Token);
        await first.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        Assert.True(first.IsCompleted);
        await startedA.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        await listener.OnNotification!("nx_omni_inbound", $"{this._organizationB.Value}:y", cts.Token).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        await startedB.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        blockA.SetResult(s_empty);
        await cts.CancelAsync().ConfigureAwait(true);
        await running.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
    }

    [Fact]
    public async Task Notification_BurstForOneOrganization_IsCoalescedIntoOneQueuedRun()
    {
        TaskCompletionSource<IReadOnlyList<InboundEventRecord>> blockA = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource startedA = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource secondClaim = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        _ = this._events.ClaimInboundEventsAsync(this._organizationA, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    _ = startedA.TrySetResult();
                    return blockA.Task;
                }

                _ = secondClaim.TrySetResult();
                return Task.FromResult(s_empty);
            });
        CapturingListener listener = new();
        using CancellationTokenSource cts = new();
        using OmnichannelInboundWorker worker = this.CreateWorker(listener);
        Task running = worker.RunAsync(cts.Token);
        await listener.Ready.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        await listener.OnNotification!("nx_omni_inbound", $"{this._organizationA.Value}:0", cts.Token).ConfigureAwait(true);
        await startedA.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        for (int i = 1; i <= 4; i++)
        {
            await listener.OnNotification!("nx_omni_inbound", $"{this._organizationA.Value}:{i}", cts.Token).ConfigureAwait(true);
        }

        blockA.SetResult(s_empty);
        await secondClaim.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        await cts.CancelAsync().ConfigureAwait(true);
        await running.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        int total = Volatile.Read(ref calls);
        Assert.InRange(total, 2, 3);
    }

    [Fact]
    public async Task Notification_OrganizationRunThrows_IsLoggedAndTheNextNotificationStillWorks()
    {
        InboundEventRecord ea = Event();
        TaskCompletionSource failed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource processed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        _ = this._events.ClaimInboundEventsAsync(this._organizationA, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    _ = failed.TrySetResult();
                    return Task.FromException<IReadOnlyList<InboundEventRecord>>(new TimeoutException());
                }

                return Task.FromResult<IReadOnlyList<InboundEventRecord>>(Volatile.Read(ref calls) == 2 ? [ea] : s_empty);
            });
        _ = this._events.DeadLetterInboundEventAsync(this._organizationA, ea.Id, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _ = processed.TrySetResult();
                return Task.CompletedTask;
            });
        CapturingListener listener = new();
        using CancellationTokenSource cts = new();
        using OmnichannelInboundWorker worker = this.CreateWorker(listener);
        Task running = worker.RunAsync(cts.Token);
        await listener.Ready.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        await listener.OnNotification!("nx_omni_inbound", $"{this._organizationA.Value}:1", cts.Token).ConfigureAwait(true);
        await failed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        await WaitForLogAsync(this._logger, 3107).ConfigureAwait(true);
        await listener.OnNotification!("nx_omni_inbound", $"{this._organizationA.Value}:2", cts.Token).ConfigureAwait(true);
        await processed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        await cts.CancelAsync().ConfigureAwait(true);
        await running.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        LogEntry entry = Assert.Single(this._logger.Entries, e => e.EventId.Id == 3107);
        Assert.Contains(nameof(TimeoutException), entry.Message, StringComparison.Ordinal);
        Assert.Null(entry.Exception);
    }

    [Fact]
    public async Task Connected_CatchUpSweep_DoesNotWaitForTheBacklog()
    {
        InboundEventRecord eb = Event();
        TaskCompletionSource<IReadOnlyList<InboundEventRecord>> blockA = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource processedB = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = this._organizations.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<OrganizationId>>([this._organizationA, this._organizationB]));
        _ = this._events.ClaimInboundEventsAsync(this._organizationA, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(_ => blockA.Task);
        _ = this._events.ClaimInboundEventsAsync(this._organizationB, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<InboundEventRecord>>([eb]), Task.FromResult(s_empty));
        _ = this._events.DeadLetterInboundEventAsync(this._organizationB, eb.Id, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _ = processedB.TrySetResult();
                return Task.CompletedTask;
            });
        CapturingListener listener = new();
        using CancellationTokenSource cts = new();
        using OmnichannelInboundWorker worker = this.CreateWorker(listener);
        Task running = worker.RunAsync(cts.Token);
        await listener.Ready.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        await listener.OnConnected!(cts.Token).WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        await processedB.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);

        blockA.SetResult(s_empty);
        await cts.CancelAsync().ConfigureAwait(true);
        await running.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(true, nameof(InvalidOperationException))]
    [InlineData(false, "none")]
    public async Task Run_ListenerEndsBeforeTheStop_IsLoggedOnceAtOnce_AndTheSweepStillAppliesPendingEvents(bool fails, string exceptionType)
    {
        InboundEventRecord pending = Event();
        TaskCompletionSource processed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource listening = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = this._organizations.ListOrganizationIdsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<OrganizationId>>([this._organizationA]));
        _ = this._events.ClaimInboundEventsAsync(this._organizationA, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<InboundEventRecord>>([pending]), Task.FromResult(s_empty));
        _ = this._events.DeadLetterInboundEventAsync(this._organizationA, pending.Id, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _ = processed.TrySetResult();
                return Task.CompletedTask;
            });
        IPostgresNotificationListener listener = Substitute.For<IPostgresNotificationListener>();
        _ = listener.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<Func<string, string, CancellationToken, Task>>(), Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(listening.Task);
        using CancellationTokenSource cts = new();
        using OmnichannelInboundWorker worker = this.CreateWorker(listener);
        Task running = worker.RunAsync(cts.Token);

        if (fails)
        {
            listening.SetException(new InvalidOperationException("secret customer text"));
        }
        else
        {
            listening.SetResult();
        }

        await WaitForLogAsync(this._logger, 3115).ConfigureAwait(true);
        this._time.Advance(TimeSpan.FromMinutes(30));
        await processed.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        Assert.False(running.IsCompleted);

        await cts.CancelAsync().ConfigureAwait(true);
        await running.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        LogEntry entry = Assert.Single(this._logger.Entries, e => e.EventId.Id == 3115);
        Assert.Contains($"ExceptionType={exceptionType}.", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", entry.Message, StringComparison.Ordinal);
        Assert.Null(entry.Exception);
    }

    [Fact]
    public async Task Run_ListenerRunsOutOfMemory_IsLoggedAtOnce_AndStillFailsTheRunAtTheStop()
    {
        IPostgresNotificationListener listener = Substitute.For<IPostgresNotificationListener>();
        _ = listener.RunAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<Func<string, string, CancellationToken, Task>>(), Arg.Any<Func<CancellationToken, Task>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InsufficientMemoryException()));
        using CancellationTokenSource cts = new();
        using OmnichannelInboundWorker worker = this.CreateWorker(listener);
        Task running = worker.RunAsync(cts.Token);

        await WaitForLogAsync(this._logger, 3115).ConfigureAwait(true);
        Assert.False(running.IsCompleted);

        await cts.CancelAsync().ConfigureAwait(true);
        _ = await Assert.ThrowsAsync<InsufficientMemoryException>(() => running.WaitAsync(TimeSpan.FromSeconds(10))).ConfigureAwait(true);
        _ = Assert.Single(this._logger.Entries, e => e.EventId.Id == 3115);
    }

    private static async Task WaitForLogAsync(RecordingLogger logger, int eventId)
    {
        // Failure guard only: the entry is written by the scheduled run right after the claim fault.
        using CancellationTokenSource guard = new(TimeSpan.FromSeconds(10));
        while (!logger.Entries.Any(e => e.EventId.Id == eventId))
        {
            await Task.Yield();
            guard.Token.ThrowIfCancellationRequested();
        }
    }

    private static InboundEventRecord Event()
        => new()
        {
            OrganizationId = OrganizationId.NewVersion7(),
            Id = Guid.CreateVersion7(),
            ChannelAccountId = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            ProviderEventKey = "msg:m1",
            PayloadJson = JsonSerializer.Serialize(
                new InboundEventPayload(99, "thread-1", "m1", Text: "text"),
                OmnichannelPayloadJsonContext.Default.InboundEventPayload),
            Attempts = 1,
        };

    private OmnichannelInboundWorker CreateWorker(IPostgresNotificationListener? listener = null)
        => new(
            this._organizations,
            this._events,
            Substitute.For<IInboundMessageStore>(),
            Substitute.For<IMediaObjectStore>(),
            Substitute.For<IConversationStore>(),
            Substitute.For<IChannelMessageStore>(),
            listener ?? new CapturingListener(),
            Substitute.For<IConversationRealtimeNotifier>(),
            Substitute.For<IContactRealtimeNotifier>(), Substitute.For<IDealRealtimeNotifier>(),
            this._time,
            TimeSpan.FromMinutes(30),
            this._logger, Substitute.For<IRoutingService>(), Substitute.For<IInboxStore>());

    private sealed class CapturingListener : IPostgresNotificationListener
    {
        public Func<string, string, CancellationToken, Task>? OnNotification { get; private set; }

        public Func<CancellationToken, Task>? OnConnected { get; private set; }

        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task RunAsync(
            IReadOnlyList<string> channels,
            Func<string, string, CancellationToken, Task> onNotification,
            Func<CancellationToken, Task> onConnected,
            CancellationToken ct)
        {
            this.OnNotification = onNotification;
            this.OnConnected = onConnected;
            _ = this.Ready.TrySetResult();
            return Task.Delay(Timeout.Infinite, ct);
        }
    }
}
