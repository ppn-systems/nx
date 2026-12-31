// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Satellites.Runtime.Hosting;
using Nx.Satellites.Runtime.Outbound;
using Nx.Satellites.Runtime.Ports;
using Nx.Satellites.TestDoubles;
using Xunit;

namespace Nx.Satellites.Runtime.Tests;

public sealed class OutboundDeliveryLoopTests
{
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IOutboundJobStore _jobs = Substitute.For<IOutboundJobStore>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly CapturingLogger _logger = new();
    private readonly ScriptedSender _sender = new();

    [Fact]
    public async Task Reclaim_IsLoggedOnlyWhenSomethingWasRecovered()
    {
        _ = this.Claim();
        OutboundDeliveryLoop loop = this.Create();

        await loop.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);
        Assert.DoesNotContain(_logger.Lines, static l => l.Contains("Recovered stale", StringComparison.Ordinal));

        _ = _jobs.ClaimOutboundJobsAsync(
            _organization, _account, Arg.Do<OutboundTakeBack>(static t => t.TakenBack!(new OutboundReclaimResult(2, 1))), Arg.Any<int>(), Arg.Any<CancellationToken>());
        await loop.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);
        Assert.Contains(_logger.Lines, static l => l.Contains("2 requeued, 1 failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CancelledMidBatch_ReleasesUnstartedJobsWithANonCancelledToken()
    {
        OutboundJobRecord first = this.Claim(2)[0];
        using CancellationTokenSource cts = new();
        _sender.OnDeliver = async (job, _, ct) =>
        {
            await cts.CancelAsync().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        };
        CancellationToken released = default;
        _ = _jobs.ReleaseUnstartedOutboundJobsAsync(_organization, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Do<CancellationToken>(t => released = t)).Returns(Task.CompletedTask);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => this.Create().ProcessAccountAsync(_organization, _account, cts.Token)).ConfigureAwait(true);

        _ = _jobs.Received(1).ReleaseUnstartedOutboundJobsAsync(_organization, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2 && ids.Any(i => i == first.Id)), Arg.Any<CancellationToken>());
        Assert.False(released.IsCancellationRequested);
        Assert.NotEqual(cts.Token, released);
    }

    [Fact]
    public async Task StopBetweenTheFenceAndTheCall_MakesNoCallAndSchedulesARetry()
    {
        OutboundJobRecord job = this.Claim()[0];
        using CancellationTokenSource stop = new();
        _ = _jobs.MarkOutboundSendStartedAsync(_organization, job.Id, Arg.Any<CancellationToken>()).Returns(async _ =>
        {
            await stop.CancelAsync().ConfigureAwait(false);
            return true;
        });
        int calls = 0;
        _sender.OnDeliver = async (delivering, attempt, ct) =>
        {
            _ = await new OutboundJobLedger(_jobs, _time, _logger).TryStartSendAsync(_organization, attempt, ct).ConfigureAwait(false);
            _ = await ProviderCall.RunAsync(TimeSpan.FromSeconds(30), _time, _ => Task.FromResult(++calls), ct).ConfigureAwait(false);
        };

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => this.Create().ProcessAccountAsync(_organization, _account, stop.Token)).ConfigureAwait(true);

        Assert.Equal(0, calls);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "connector_stopping", Arg.Is<DateTimeOffset?>(d => d != null), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StopArrivingDuringTheClaim_DeliversNothingAndReleasesTheJobs()
    {
        OutboundJobRecord job = TestJob(_account);
        using CancellationTokenSource stop = new();
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                await stop.CancelAsync().ConfigureAwait(false);
                return [job];
            });
        int delivered = 0;
        _sender.OnDeliver = (_, _, _) =>
        {
            delivered++;
            return Task.CompletedTask;
        };

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => this.Create().ProcessAccountAsync(_organization, _account, stop.Token)).ConfigureAwait(true);

        Assert.Equal(0, delivered);
        _ = _jobs.Received(1).ReleaseUnstartedOutboundJobsAsync(_organization, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(job.Id)), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Pass_TakesBackWhateverTheHoldSays_AndAsksForJobsOnlyWhenItMayDeliver(bool mayDeliver)
    {
        OutboundDeliveryLoop loop = new(_jobs, _sender, new OutboundJobLedger(_jobs, _time, _logger), _logger, _ => mayDeliver);

        await loop.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).ClaimOutboundJobsAsync(
            _organization,
            _account,
            Arg.Is<OutboundTakeBack>(static t => t.ClaimLease == OutboundDeliveryPolicy.ClaimLease && t.SendLease == OutboundDeliveryPolicy.SendLease
                && t.MaxAttempts == OutboundDeliveryPolicy.MaxAttempts && t.InactiveReason == null),
            mayDeliver ? OutboundDeliveryPolicy.ClaimLimit : 0,
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Write_HasItsLimitOnlyOnceStopped_AndALostOneIsLoggedByType()
    {
        using CancellationTokenSource stop = new();
        CancellationToken writing = default;
        Task write = new OutboundJobLedger(_jobs, _time, _logger).RecordAsync(
            ct =>
            {
                writing = ct;
                return Task.Delay(Timeout.InfiniteTimeSpan, ct);
            },
            stop.Token);

        _time.Advance(ShutdownTiming.WriteLimit * 10);
        Assert.False(writing.IsCancellationRequested);

        await stop.CancelAsync().ConfigureAwait(true);
        _time.Advance(ShutdownTiming.WriteLimit);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => write.WaitAsync(TimeSpan.FromSeconds(10))).ConfigureAwait(true);
        Assert.Contains(_logger.Lines, static l => l.Contains("lost during a stop (TaskCanceledException)", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Release_ThatHangsDuringAStop_EndsAtTheWriteLimit()
    {
        _ = this.Claim(2);
        using CancellationTokenSource stop = new();
        TaskCompletionSource releasing = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _jobs.ReleaseUnstartedOutboundJobsAsync(_organization, Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _ = releasing.TrySetResult();
                return Task.Delay(Timeout.InfiniteTimeSpan, call.Arg<CancellationToken>());
            });
        _sender.OnDeliver = async (_, _, ct) =>
        {
            await stop.CancelAsync().ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        };

        Task pass = this.Create().ProcessAccountAsync(_organization, _account, stop.Token);
        await releasing.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        _time.Advance(ShutdownTiming.WriteLimit);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pass.WaitAsync(TimeSpan.FromSeconds(10))).ConfigureAwait(true);
    }

    [Fact]
    public async Task FaultingJob_DoesNotStrandTheRestAndIsFailedRetryableBeforeSendStarted()
    {
        IReadOnlyList<OutboundJobRecord> claimed = this.Claim(2);
        List<Guid> delivered = [];
        _sender.OnDeliver = (job, _, _) =>
        {
            delivered.Add(job.Id);
            return job.Id == claimed[0].Id ? throw new InvalidOperationException("boom") : Task.CompletedTask;
        };

        await this.Create().ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Equal([claimed[0].Id, claimed[1].Id], delivered);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, claimed[0].Id, "internal_error", Arg.Is<DateTimeOffset?>(d => d != null), Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceive().ReleaseUnstartedOutboundJobsAsync(Arg.Any<OrganizationId>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FaultingJobAfterSendStarted_IsFailedNonRetryable()
    {
        OutboundJobRecord job = this.Claim()[0];
        _ = _jobs.MarkOutboundSendStartedAsync(_organization, job.Id, Arg.Any<CancellationToken>()).Returns(true);
        _sender.OnDeliver = async (j, attempt, ct) =>
        {
            Assert.True(await new OutboundJobLedger(_jobs, _time, _logger).TryStartSendAsync(_organization, attempt, ct).ConfigureAwait(false));
            throw new InvalidOperationException("boom");
        };

        await this.Create().ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "send_outcome_unknown", null, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(1, true, OutboundJobKind.Send, true)]
    [InlineData(1, false, OutboundJobKind.Send, false)]
    [InlineData(OutboundDeliveryPolicy.MaxAttempts, true, OutboundJobKind.Send, false)]
    [InlineData(1, true, OutboundJobKind.React, false)]
    public async Task FailedJob_HoldsTheLaterSendsOfItsConversationOnlyWhileARetryIsDue(int attempts, bool retryable, OutboundJobKind kind, bool holds)
    {
        Guid conversation = Guid.CreateVersion7();
        OutboundJobRecord first = TestJob(_account) with { ConversationId = conversation, Attempts = attempts, Kind = kind };
        OutboundJobRecord later = TestJob(_account) with { ConversationId = conversation };
        OutboundJobRecord reaction = TestJob(_account) with { ConversationId = conversation, Kind = OutboundJobKind.React };
        OutboundJobRecord other = TestJob(_account);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([first, later, reaction, other]);
        List<Guid> delivered = [];
        OutboundJobLedger ledger = new(_jobs, _time, _logger);
        _sender.OnDeliver = async (job, _, ct) =>
        {
            delivered.Add(job.Id);
            if (job.Id == first.Id)
            {
                await ledger.FailAsync(_organization, job, "rate_limited", retryable, ct).ConfigureAwait(false);
            }
        };

        await new OutboundDeliveryLoop(_jobs, _sender, ledger, _logger).ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Equal(holds ? [first.Id, reaction.Id, other.Id] : [first.Id, later.Id, reaction.Id, other.Id], delivered);
        _ = _jobs.Received(holds ? 1 : 0).ReleaseUnstartedOutboundJobsAsync(
            _organization, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(later.Id)), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task JobThatStaysClaimedElsewhere_HoldsTheLaterSendsOfItsConversation(bool recordingFails)
    {
        Guid conversation = Guid.CreateVersion7();
        OutboundJobRecord first = TestJob(_account) with { ConversationId = conversation };
        OutboundJobRecord later = TestJob(_account) with { ConversationId = conversation };
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([first, later]);
        if (recordingFails)
        {
            // Nothing can be written: the first job stays claimed.
            _ = _jobs.FailOutboundJobAsync(_organization, first.Id, Arg.Any<string>(), Arg.Any<DateTimeOffset?>(), Arg.Any<CancellationToken>())
                .ThrowsAsync(new InvalidOperationException("database"));
        }

        List<Guid> delivered = [];
        OutboundJobLedger ledger = new(_jobs, _time, _logger);
        _sender.OnDeliver = async (job, attempt, ct) =>
        {
            delivered.Add(job.Id);
            if (recordingFails)
            {
                await ledger.FailAsync(_organization, job, "account_not_active", false, ct).ConfigureAwait(false);
            }
            else
            {
                // The fence is refused (the substitute returns false): another claim owns the job.
                Assert.False(await ledger.TryStartSendAsync(_organization, attempt, ct).ConfigureAwait(false));
            }
        };

        await new OutboundDeliveryLoop(_jobs, _sender, ledger, _logger).ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Equal([first.Id], delivered);
        _ = _jobs.Received(1).ReleaseUnstartedOutboundJobsAsync(
            _organization, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(later.Id)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task FailPending_FailsTheStaleClaimsBeforeThePendingJobs()
    {
        OutboundJobRecord job = this.Claim()[0];
        _ = _jobs.ClaimOutboundJobsAsync(
            _organization, _account, Arg.Do<OutboundTakeBack>(static t => t.TakenBack!(new OutboundReclaimResult(0, 2))), Arg.Any<int>(), Arg.Any<CancellationToken>());

        await this.Create().FailPendingAsync(_organization, _account, default).ConfigureAwait(true);

        Received.InOrder(() =>
        {
            _ = _jobs.ClaimOutboundJobsAsync(
                _organization,
                _account,
                Arg.Is<OutboundTakeBack>(static t => t.ClaimLease == OutboundDeliveryPolicy.ClaimLease && t.SendLease == OutboundDeliveryPolicy.SendLease && t.InactiveReason == "account_not_active"),
                Arg.Is<int>(static n => n > 0),
                Arg.Any<CancellationToken>());
            _ = _jobs.FailOutboundJobsAsync(_organization, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(job.Id)), "account_not_active", Arg.Any<CancellationToken>());
        });
        _ = _jobs.DidNotReceive().ClaimOutboundJobsAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Is<OutboundTakeBack>(static t => t.InactiveReason == null), Arg.Any<int>(), Arg.Any<CancellationToken>());
        Assert.Contains(_logger.Lines, static l => l.Contains("0 requeued, 2 failed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task SameAccount_PassesNeverOverlap()
    {
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<IReadOnlyList<OutboundJobRecord>>([TestJob()]));
        int running = 0;
        int maxRunning = 0;
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _sender.OnDeliver = async (_, _, _) =>
        {
            int now = Interlocked.Increment(ref running);
            int seen;
            while ((seen = Volatile.Read(ref maxRunning)) < now && Interlocked.CompareExchange(ref maxRunning, now, seen) != seen)
            {
            }

            await release.Task.ConfigureAwait(false);
            _ = Interlocked.Decrement(ref running);
        };
        OutboundDeliveryLoop loop = this.Create();

        // The first pass holds its delivery open. Each later call runs on this thread until it first waits,
        // so an overlapping pass would already be inside a delivery when the call returns.
        Task passes = Task.WhenAll(loop.ProcessAccountAsync(_organization, _account, default), loop.ProcessAccountAsync(_organization, _account, default), loop.ProcessAccountAsync(_organization, _account, default));
        release.SetResult();
        await passes.ConfigureAwait(true);

        Assert.Equal(1, maxRunning);
    }

    [Fact]
    public async Task FailPending_ClaimsThenFailsOnceInOneCall()
    {
        IReadOnlyList<OutboundJobRecord> claimed = this.Claim(3);

        await this.Create().FailPendingAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobsAsync(_organization, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 3 && ids.Any(i => i == claimed[2].Id)), "account_not_active", Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceive().FailOutboundJobAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<DateTimeOffset?>(), Arg.Any<CancellationToken>());
        Assert.Equal(0, _sender.BatchCount);
    }

    [Fact]
    public async Task BeginBatchThrows_StillReleasesClaimedJobs()
    {
        IReadOnlyList<OutboundJobRecord> claimed = this.Claim(2);
        _sender.BeginThrows = true;

        _ = await Assert.ThrowsAsync<InvalidOperationException>(() => this.Create().ProcessAccountAsync(_organization, _account, default)).ConfigureAwait(true);

        _ = _jobs.Received(1).ReleaseUnstartedOutboundJobsAsync(_organization, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2 && ids.Any(i => i == claimed[0].Id)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Refusal_StopsTheBatchAndPausesThatAccountOnly()
    {
        IReadOnlyList<OutboundJobRecord> claimed = this.Claim(3);
        Guid otherAccount = Guid.CreateVersion7();
        OutboundJobRecord elsewhere = TestJob(otherAccount);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, otherAccount, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([elsewhere]);
        OutboundJobLedger ledger = new(_jobs, _time, _logger);
        List<Guid> delivered = [];
        DateTimeOffset until = _time.GetUtcNow().AddMinutes(5);
        _sender.OnDeliver = async (job, _, ct) =>
        {
            delivered.Add(job.Id);
            if (job.Id == claimed[0].Id && delivered.Count == 1)
            {
                await ledger.RefuseUntilAsync(_organization, job, "rate_limited", until, ct).ConfigureAwait(false);
            }
        };
        OutboundDeliveryLoop loop = new(_jobs, _sender, ledger, _logger);

        await loop.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromMinutes(5) - TimeSpan.FromSeconds(1));
        await loop.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);
        await loop.ProcessAccountAsync(_organization, otherAccount, default).ConfigureAwait(true);

        Assert.Equal([claimed[0].Id, elsewhere.Id], delivered);
        _ = _jobs.Received(1).ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>());
        _ = _jobs.Received(1).DeferOutboundJobAsync(_organization, claimed[0].Id, "rate_limited", until, Arg.Any<CancellationToken>());
        _ = _jobs.Received(1).ReleaseUnstartedOutboundJobsAsync(
            _organization, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2 && !ids.Contains(claimed[0].Id)), Arg.Any<CancellationToken>());

        _time.Advance(TimeSpan.FromSeconds(1));
        await loop.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);
        _ = _jobs.Received(2).ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null, 1, 30)]
    [InlineData(null, 2, 120)]
    [InlineData(null, 9, 600)]
    [InlineData(-60, 1, 30)]
    [InlineData(1140, 3, 1140)]
    [InlineData(360000, 1, 3600)]
    public void PauseUntil_TakesTheStatedTimeWithinTheBound(int? statedSeconds, int refusals, int expectedSeconds)
    {
        DateTimeOffset now = _time.GetUtcNow();

        DateTimeOffset until = OutboundDeliveryPolicy.PauseUntil(now, statedSeconds is { } s ? now.AddSeconds(s) : null, refusals);

        Assert.Equal(now.AddSeconds(expectedSeconds), until);
    }

    [Fact]
    public void ThrottleLimit_IsCountedFromTheTimeInTheMessageId()
    {
        DateTimeOffset written = _time.GetUtcNow();
        Guid message = Guid.CreateVersion7(written);

        Assert.False(OutboundDeliveryPolicy.OutlivesThrottleLimit(message, written.AddHours(24).AddMilliseconds(-1)));
        Assert.True(OutboundDeliveryPolicy.OutlivesThrottleLimit(message, written.AddHours(24)));
        Assert.True(OutboundDeliveryPolicy.OutlivesThrottleLimit(Guid.NewGuid(), written));
    }

    private static OutboundJobRecord TestJob(Guid? account = null)
        => new()
        {
            OrganizationId = OrganizationId.NewVersion7(),
            Id = Guid.CreateVersion7(),
            ChannelAccountId = account ?? Guid.CreateVersion7(),
            ConversationId = Guid.CreateVersion7(),
            MessageId = Guid.CreateVersion7(),
            State = OutboundJobState.Sending,
            Attempts = 1,
            Kind = OutboundJobKind.Send,
        };

    private OutboundDeliveryLoop Create()
        => new(_jobs, _sender, new OutboundJobLedger(_jobs, _time, _logger), _logger);

    private IReadOnlyList<OutboundJobRecord> Claim(int count = 1)
    {
        List<OutboundJobRecord> list = [];
        for (int i = 0; i < count; i++)
        {
            list.Add(TestJob(_account));
        }

        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(list);
        return list;
    }

    private sealed class ScriptedSender : IMessageSender
    {
        public Func<OutboundJobRecord, OutboundAttempt, CancellationToken, Task> OnDeliver { get; set; } = static (_, _, _) => Task.CompletedTask;

        public bool BeginThrows { get; set; }

        public int BatchCount { get; private set; }

        public ChannelKind Kind => ChannelKind.FacebookPage;

        public Task<IMessageSendBatch> BeginBatchAsync(OrganizationId organizationId, Guid channelAccountId, CancellationToken ct)
        {
            this.BatchCount++;
            return this.BeginThrows ? throw new InvalidOperationException("begin") : Task.FromResult<IMessageSendBatch>(new Batch(this));
        }

        private sealed class Batch(ScriptedSender owner) : IMessageSendBatch
        {
            public Task DeliverAsync(OutboundJobRecord job, OutboundAttempt attempt, CancellationToken ct) => owner.OnDeliver(job, attempt, ct);
        }
    }
}
