// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Configuration;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Endpoints;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloOutboundTimeoutTests
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(10);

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
    private readonly ZaloOutboundSender _sender;

    public ZaloOutboundTimeoutTests()
    {
        _sender = new ZaloOutboundSender(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, TimeSpan.Zero, NullLogger.Instance);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        _ = _sessions.GetSession(_account).Returns(TestData.Session(TestData.Material()));
        _ = _jobs.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
    }

    [Fact]
    public async Task Characterize_OperationCanceledWithLiveToken_AfterFence_FailsNonRetryable_AndIsNotResent()
    {
        OutboundJobRecord job = this.QueueTextJob(attempts: 1);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TaskCanceledException("http timeout"));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "internal_error", null, Arg.Any<CancellationToken>());
        _ = _api.Received(1).SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Characterize_TransportError_AfterFence_IsRetried()
    {
        OutboundJobRecord job = this.QueueTextJob(attempts: 1);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new System.Net.Http.HttpRequestException("down"));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "transport_error", _time.GetUtcNow().AddSeconds(30), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Characterize_ShutdownCancellation_AfterFence_DoesNotFailTheJob()
    {
        OutboundJobRecord job = this.QueueTextJob(attempts: 1);
        using CancellationTokenSource shutdown = new();
        TaskCompletionSource began = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => HangAsync(began, call.Arg<CancellationToken>()));

        Task run = _sender.ProcessAccountAsync(_organization, _account, shutdown.Token);
        await began.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        await shutdown.CancelAsync().ConfigureAwait(true);

        _ = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(TimeSpan.FromSeconds(10))).ConfigureAwait(true);
        _ = _jobs.DidNotReceiveWithAnyArgs().FailOutboundJobAsync(default, default, default!, default, default);

        // The sender still lists the started job in the release call; the statement itself only touches jobs whose
        // send_started_at is NULL (OmnichannelSql.ReleaseUnstartedOutboundJobs), so the started job stays `sending`.
        _ = _jobs.Received(1).ReleaseUnstartedOutboundJobsAsync(_organization, Arg.Is<System.Collections.Generic.IReadOnlyCollection<Guid>>(ids => ids.Contains(job.Id)), CancellationToken.None);
    }

    [Fact]
    public async Task CallTimeout_TextSend_NeverReturns_FailsAsOutcomeUnknown_AndIsNotResent()
    {
        RecordingLogger logger = new();
        ZaloOutboundSender sender = this.NewSender(logger);
        OutboundJobRecord job = this.QueueTextJob(attempts: 1);
        TaskCompletionSource began = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => HangAsync(began, call.Arg<CancellationToken>()));

        Task run = sender.ProcessAccountAsync(_organization, _account, default);
        await began.Task.WaitAsync(s_wait).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromSeconds(30));
        await run.WaitAsync(s_wait).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "send_outcome_unknown", null, Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceiveWithAnyArgs().CompleteOutboundJobAsync(default, default, default!, default!, default);
        _ = _api.Received(1).SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        _ = Assert.Single(logger.Messages, static m => m.Contains("timed out", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("quote")]
    [InlineData("image")]
    [InlineData("react")]
    public async Task CallTimeout_EveryProviderCall_FailsAsOutcomeUnknown(string call)
    {
        FakeBlobStore blobs = new();
        ZaloOutboundSender sender = new(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, TimeSpan.Zero, NullLogger.Instance, blobs, callTimeout: TimeSpan.FromSeconds(30));
        TaskCompletionSource began = new(TaskCreationOptions.RunContinuationsAsynchronously);
        OutboundJobRecord job = this.QueueTextJob(attempts: 1);
        switch (call)
        {
            case "quote":
                _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
                    .Returns(new OutboundDispatch(job.Id, _account, job.ConversationId, job.MessageId, "thread-9", "hi", null, Guid.CreateVersion7()));
                _ = _jobs.GetQuoteDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>()).Returns(new QuoteDispatch(job.Id, "thread-9", "q-1", "cli-q", "peer", "quoted", 1700000000000L));
                _ = _api.SendQuoteAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<QuoteDispatch>(), Arg.Any<CancellationToken>())
                    .Returns(c => HangAsync(began, c.Arg<CancellationToken>()));
                break;
            case "image":
                _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
                    .Returns(new OutboundDispatch(job.Id, _account, job.ConversationId, job.MessageId, "thread-9", "hi", Guid.CreateVersion7()));
                _ = _media.GetOutboundAttachmentAsync(_organization, job.Id, Arg.Any<CancellationToken>()).Returns(new OutboundAttachment("k", "a.png", "image/png", MediaBytes.Png.Length));
                blobs.Objects["k"] = (MediaBytes.Png, "image/png");
                _ = _api.SendImageAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
                    .Returns(c => HangAsync(began, c.Arg<CancellationToken>()));
                break;
            default:
                OutboundJobRecord action = job with { Kind = OutboundJobKind.React };
                _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([action]);
                _ = _actions.GetActionDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
                    .Returns(new ActionDispatch(job.Id, job.MessageId, "thread-9", "m-1", "cli-1", Reaction.Like));
                _ = _api.AddReactionAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<ZaloReactionType>(), Arg.Any<CancellationToken>())
                    .Returns(c => HangVoidAsync(began, c.Arg<CancellationToken>()));
                break;
        }

        Task run = sender.ProcessAccountAsync(_organization, _account, default);
        await began.Task.WaitAsync(s_wait).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromSeconds(30));
        await run.WaitAsync(s_wait).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "send_outcome_unknown", null, Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceiveWithAnyArgs().CompleteOutboundJobAsync(default, default, default!, default!, default);
        _ = _actions.DidNotReceiveWithAnyArgs().CompleteActionJobAsync(default, default, default);
    }

    [Fact]
    public async Task CallTimeout_DoesNotStrandTheBatch()
    {
        ZaloOutboundSender sender = this.NewSender(NullLogger.Instance);
        OutboundJobRecord first = this.QueueTextJob(attempts: 1);
        OutboundJobRecord second = first with { Id = Guid.CreateVersion7() };
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([first, second]);
        _ = _jobs.GetOutboundDispatchAsync(_organization, second.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(second.Id, _account, second.ConversationId, second.MessageId, "thread-10", "hai", null));
        TaskCompletionSource began = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), "thread-9", Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => HangAsync(began, call.Arg<CancellationToken>()));
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), "thread-10", Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new ZaloSendResult("m2", "c2"));

        Task run = sender.ProcessAccountAsync(_organization, _account, default);
        await began.Task.WaitAsync(s_wait).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromSeconds(30));
        await run.WaitAsync(s_wait).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, first.Id, "send_outcome_unknown", null, Arg.Any<CancellationToken>());
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, second.Id, "m2", "c2", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CallTimeout_CallFinishingJustBeforeDeadline_IsRecordedAsSent()
    {
        ZaloOutboundSender sender = this.NewSender(NullLogger.Instance);
        OutboundJobRecord job = this.QueueTextJob(attempts: 1);
        TaskCompletionSource began = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                _ = began.TrySetResult();
                await finish.Task.ConfigureAwait(false);
                return new ZaloSendResult("m", "c");
            });

        Task run = sender.ProcessAccountAsync(_organization, _account, default);
        await began.Task.WaitAsync(s_wait).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromSeconds(29));
        _ = finish.TrySetResult();
        await run.WaitAsync(s_wait).ConfigureAwait(true);

        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, job.Id, "m", "c", Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceiveWithAnyArgs().FailOutboundJobAsync(default, default, default!, default, default);
    }

    [Fact]
    public async Task CallTimeout_AppliesToTheProviderCallOnly_DatabaseCallsGetTheOuterToken()
    {
        ZaloOutboundSender sender = this.NewSender(NullLogger.Instance);
        OutboundJobRecord ok = this.QueueTextJob(attempts: 1);
        OutboundJobRecord bad = ok with { Id = Guid.CreateVersion7() };
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([ok, bad]);
        _ = _jobs.GetOutboundDispatchAsync(_organization, bad.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(bad.Id, _account, bad.ConversationId, bad.MessageId, "thread-10", "hai", null));
        CancellationToken providerToken = default;
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), "thread-9", Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                providerToken = call.Arg<CancellationToken>();
                return Task.FromResult(new ZaloSendResult("m", "c"));
            });
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), "thread-10", Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new System.Net.Http.HttpRequestException("down"));
        using CancellationTokenSource outer = new();

        await sender.ProcessAccountAsync(_organization, _account, outer.Token).ConfigureAwait(true);

        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, ok.Id, "m", "c", outer.Token);
        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, bad.Id, "transport_error", Arg.Any<DateTimeOffset?>(), outer.Token);
        Assert.NotEqual(outer.Token, providerToken);
    }

    [Fact]
    public void CallTimeout_PlusSpacing_ForAFullClaimBatch_StaysBelowTheClaimLease()
    {
        ZaloConnectorOptions options = ZaloConnectorOptions.Load(ZaloConnectorOptionsTests.Env());

        TimeSpan batch = (options.CallTimeout + options.SendMinInterval) * OutboundDeliveryPolicy.ClaimLimit;

        Assert.Equal(TimeSpan.FromSeconds(630), batch);
        Assert.True(batch < OutboundDeliveryPolicy.ClaimLease);
    }

    private static async Task HangVoidAsync(TaskCompletionSource began, CancellationToken ct)
    {
        _ = began.TrySetResult();
        await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
    }

    private static async Task<ZaloSendResult> HangAsync(TaskCompletionSource began, CancellationToken ct)
    {
        _ = began.TrySetResult();
        await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
        return new ZaloSendResult("never", "never");
    }

    private ZaloOutboundSender NewSender(ILogger logger)
        => new(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, TimeSpan.Zero, logger, callTimeout: TimeSpan.FromSeconds(30));

    private OutboundJobRecord QueueTextJob(int attempts)
    {
        OutboundJobRecord job = new()
        {
            OrganizationId = _organization,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = _account,
            ConversationId = Guid.CreateVersion7(),
            MessageId = Guid.CreateVersion7(),
            State = OutboundJobState.Sending,
            Attempts = attempts,
        };
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([job]);
        _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(job.Id, _account, job.ConversationId, job.MessageId, "thread-9", "xin chào", null));
        return job;
    }

    private sealed class RecordingLogger : ILogger
    {
        private readonly ConcurrentQueue<string> _messages = new();

        public IReadOnlyCollection<string> Messages => _messages;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => _messages.Enqueue(formatter(state, exception));
    }
}
