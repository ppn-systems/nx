// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Xunit;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Tests;

/// <summary>Claim recovery on the sender side: per-job fault barrier, fencing, release on cancel, reclaim before claim.</summary>
public sealed class ZaloOutboundRecoveryTests
{
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IOutboundJobStore _jobs = Substitute.For<IOutboundJobStore>();
    private readonly IMessageActionStore _actions = Substitute.For<IMessageActionStore>();
    private readonly IMessageStateStore _states = Substitute.For<IMessageStateStore>();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly IZaloSessionProvider _sessions = Substitute.For<IZaloSessionProvider>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));

    public ZaloOutboundRecoveryTests()
    {
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        _ = _sessions.GetSession(_account).Returns(TestData.Session(TestData.Material()));
        _ = _jobs.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
    }

    [Fact]
    public async Task UnexpectedException_FailsOnlyThatJob_AndDeliversTheRest()
    {
        ZaloOutboundSender sender = this.NewSender(TimeSpan.Zero);
        OutboundJobRecord job1 = this.Job("t1");
        OutboundJobRecord job2 = this.Job("t2");
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([job1, job2]);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), "t1", Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("boom"));
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), "t2", Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new ZaloSendResult("m2", "c2"));

        await sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job1.Id, "send_outcome_unknown", null, Arg.Any<CancellationToken>());
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, job2.Id, "m2", "c2", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StoreFailureBeforeSend_RequeuesTheJobForRetry()
    {
        ZaloOutboundSender sender = this.NewSender(TimeSpan.Zero);
        OutboundJobRecord job = this.Job("t1");
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([job]);
        _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("db"));

        await sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "internal_error", Arg.Is<DateTimeOffset?>(d => d != null), Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendTextAsync(default!, default!, default, default!, default);
    }

    [Fact]
    public async Task Cancellation_ReleasesUnstartedJobs_AndRethrows()
    {
        ZaloOutboundSender sender = this.NewSender(TimeSpan.FromSeconds(5));
        OutboundJobRecord first = this.Job("t1");
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([first]);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new ZaloSendResult("m", "c"));
        await sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        OutboundJobRecord a = this.Job("t2");
        OutboundJobRecord b = this.Job("t3");
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([a, b]);
        _api.ClearReceivedCalls();
        using CancellationTokenSource cts = new();

        Task run = sender.ProcessAccountAsync(_organization, _account, cts.Token);
        await cts.CancelAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run).ConfigureAwait(true);
        _ = _jobs.Received(1).ReleaseUnstartedOutboundJobsAsync(
            _organization,
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2 && ids.Contains(a.Id) && ids.Contains(b.Id)),
            Arg.Is<CancellationToken>(token => !token.IsCancellationRequested));
        _ = _api.DidNotReceiveWithAnyArgs().SendTextAsync(default!, default!, default, default!, default);
    }

    [Fact]
    public async Task ClaimLost_SkipsSend_WithoutFailing()
    {
        ZaloOutboundSender sender = this.NewSender(TimeSpan.Zero);
        OutboundJobRecord job = this.Job("t1");
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([job]);
        _ = _jobs.MarkOutboundSendStartedAsync(_organization, job.Id, Arg.Any<CancellationToken>()).Returns(false);

        await sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _api.DidNotReceiveWithAnyArgs().SendTextAsync(default!, default!, default, default!, default);
        _ = _jobs.DidNotReceiveWithAnyArgs().FailOutboundJobAsync(default, default, default!, default, default);
        _ = _jobs.DidNotReceiveWithAnyArgs().CompleteOutboundJobAsync(default, default, default!, default!, default);
    }

    [Fact]
    public async Task ProcessAccount_CallsReclaimBeforeClaim()
    {
        ZaloOutboundSender sender = this.NewSender(TimeSpan.Zero);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns(Array.Empty<OutboundJobRecord>());

        await sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).ClaimOutboundJobsAsync(
            _organization,
            _account,
            Arg.Is<OutboundTakeBack>(static t => t.ClaimLease == TimeSpan.FromMinutes(15) && t.SendLease == TimeSpan.FromMinutes(10) && t.MaxAttempts == 4 && t.InactiveReason == null),
            Arg.Is<int>(static n => n > 0),
            Arg.Any<CancellationToken>());
    }

    private ZaloOutboundSender NewSender(TimeSpan minInterval)
        => new(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, minInterval, NullLogger.Instance);

    private OutboundJobRecord Job(string thread)
    {
        OutboundJobRecord job = new()
        {
            OrganizationId = _organization,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = _account,
            ConversationId = Guid.CreateVersion7(),
            MessageId = Guid.CreateVersion7(),
            State = OutboundJobState.Sending,
            Attempts = 1,
        };
        _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(job.Id, _account, job.ConversationId, job.MessageId, thread, "xin chào", null));
        return job;
    }
}
