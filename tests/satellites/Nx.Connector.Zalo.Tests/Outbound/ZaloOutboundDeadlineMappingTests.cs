// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Connector.Zalo.Outbound;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Satellites.Runtime.Hosting;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Tests.Outbound;

public sealed class ZaloOutboundDeadlineMappingTests : ZaloOutboundFixture
{
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(10);

    private readonly ZaloOutboundDelivery _sender;

    public ZaloOutboundDeadlineMappingTests() => _sender = this.CreateSender(callTimeout: TimeSpan.FromSeconds(30));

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
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => WrapAsync<ZaloSendResult>(began, call.Arg<CancellationToken>(), kind));

        Task run = _sender.ProcessAccountAsync(_organization, _account, default);
        await began.Task.WaitAsync(s_wait).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromSeconds(30));
        await run.WaitAsync(s_wait).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "send_outcome_unknown", null, Arg.Any<CancellationToken>());
        _ = _jobs.DidNotReceiveWithAnyArgs().CompleteOutboundJobAsync(default, default, default!, default!, default);
        _ = _api.Received(1).SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CallTimeout_ProviderFailsBeforeDeadline_KeepsTheRetryPath()
    {
        OutboundJobRecord job = this.QueueTextJob();
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task<ZaloSendResult>>(_ => throw new ZaloApiException("boom", 5));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, OutboundFailureCodes.ProviderApiError, _time.GetUtcNow().AddSeconds(30), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CallTimeout_ShutdownWithWrappedProviderException_IsNotMappedToTimeout()
    {
        _ = this.QueueTextJob();
        using CancellationTokenSource shutdown = new();
        TaskCompletionSource began = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call => WrapAsync<ZaloSendResult>(began, call.Arg<CancellationToken>(), "http"));

        Task run = _sender.ProcessAccountAsync(_organization, _account, shutdown.Token);
        await began.Task.WaitAsync(s_wait).ConfigureAwait(true);
        await shutdown.CancelAsync().ConfigureAwait(true);
        _time.Advance(ShutdownTiming.DrainTime);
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
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([job]);
        _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(_account, job.MessageId, "thread-9", "xin chào", null));
        return job;
    }
}
