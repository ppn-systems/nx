// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloOutboundDeadlineMappingTests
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

    public ZaloOutboundDeadlineMappingTests()
    {
        _sender = new ZaloOutboundSender(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, TimeSpan.Zero, NullLogger.Instance, callTimeout: TimeSpan.FromSeconds(30));
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        _ = _sessions.GetSession(_account).Returns(TestData.Session(TestData.Material()));
        _ = _jobs.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
    }

    [Theory]
    [InlineData("http")]
    [InlineData("io")]
    [InlineData("timeout")]
    [InlineData("zalo")]
    [InlineData("other")]
    public async Task CallTimeout_ProviderWrapsOurCancellation_FailsAsOutcomeUnknown_AndIsNotRetried(string kind)
    {
        OutboundJobRecord job = this.QueueTextJob();
        TaskCompletionSource began = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => WrapAsync<ZaloSendResult>(began, call.Arg<CancellationToken>(), kind));

        Task run = _sender.ProcessAccountAsync(_organization, _account, default);
        await began.Task.WaitAsync(s_wait).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromSeconds(30));
        await run.WaitAsync(s_wait).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "send_outcome_unknown", null, Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceiveWithAnyArgs().CompleteOutboundJobAsync(default, default, default!, default!, default);
        _ = _api.Received(1).SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CallTimeout_RecallProviderWrapsOurCancellation_FailsAsOutcomeUnknown()
    {
        OutboundJobRecord job = this.QueueTextJob();
        OutboundJobRecord action = job with { Kind = OutboundJobKind.Recall };
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([action]);
        _ = _actions.GetActionDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new ActionDispatch(job.Id, action.Kind, job.MessageId, "thread-9", "m-1", "cli-1", Reaction.Like));
        TaskCompletionSource began = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _api.UndoMessageAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => WrapVoidAsync(began, call.Arg<CancellationToken>()));

        Task run = _sender.ProcessAccountAsync(_organization, _account, default);
        await began.Task.WaitAsync(s_wait).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromSeconds(30));
        await run.WaitAsync(s_wait).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "send_outcome_unknown", null, Arg.Any<CancellationToken>());
        _ = _actions.DidNotReceiveWithAnyArgs().CompleteActionJobAsync(default, default, default);
    }

    [Fact]
    public async Task CallTimeout_ProviderFailsBeforeDeadline_KeepsTheRetryPath()
    {
        OutboundJobRecord job = this.QueueTextJob();
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<ZaloSendResult>>(_ => throw new ZaloApiException("boom", 5));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "zalo_api_error", _time.GetUtcNow().AddSeconds(30), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CallTimeout_ShutdownWithWrappedProviderException_IsNotMappedToTimeout()
    {
        _ = this.QueueTextJob();
        using CancellationTokenSource shutdown = new();
        TaskCompletionSource began = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => WrapAsync<ZaloSendResult>(began, call.Arg<CancellationToken>(), "http"));

        Task run = _sender.ProcessAccountAsync(_organization, _account, shutdown.Token);
        await began.Task.WaitAsync(s_wait).ConfigureAwait(true);
        await shutdown.CancelAsync().ConfigureAwait(true);
        try
        {
            await run.WaitAsync(s_wait).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // Shutdown may surface as cancellation; the assertion below is what matters.
        }

        bool unknown = _jobs.ReceivedCalls().Any(c =>
            c.GetMethodInfo().Name == nameof(IOutboundJobStore.FailOutboundJobAsync)
            && c.GetArguments().Contains("send_outcome_unknown"));
        Assert.False(unknown);
    }

    private static async Task<T> WrapAsync<T>(TaskCompletionSource began, CancellationToken ct, string kind)
    {
        _ = began.TrySetResult();
        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException oce)
        {
            throw Wrap(kind, oce);
        }

        return default!;
    }

    private static async Task WrapVoidAsync(TaskCompletionSource began, CancellationToken ct)
    {
        _ = began.TrySetResult();
        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException oce)
        {
            throw Wrap("http", oce);
        }
    }

    private static Exception Wrap(string kind, Exception inner) => kind switch
    {
        "http" => new HttpRequestException("wrapped", inner),
        "io" => new IOException("wrapped", inner),
        "timeout" => new TimeoutException("wrapped", inner),
        "zalo" => new ZaloApiException("wrapped", 5),
        _ => new InvalidOperationException("wrapped", inner),
    };

    private OutboundJobRecord QueueTextJob()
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
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([job]);
        _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(job.Id, _account, job.ConversationId, job.MessageId, "thread-9", "xin chào", null));
        return job;
    }
}
