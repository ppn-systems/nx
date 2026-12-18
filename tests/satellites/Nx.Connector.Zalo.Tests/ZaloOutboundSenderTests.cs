// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Tests;

public sealed class ZaloOutboundSenderTests
{
    private readonly OrganizationId _org = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IOmnichannelStore _store = Substitute.For<IOmnichannelStore>();
    private readonly IZaloSessionProvider _sessions = Substitute.For<IZaloSessionProvider>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly ZaloOutboundSender _sender;

    public ZaloOutboundSenderTests()
    {
        _sender = new ZaloOutboundSender(_store, _sessions, _api, _time, TimeSpan.Zero, NullLogger.Instance);
        _ = _store.GetChannelAccountAsync(_org, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_org, _account));
        _ = _sessions.GetSession(_account).Returns(TestData.Session(TestData.Material()));
    }

    [Fact]
    public async Task Success_CompletesJobWithProviderId()
    {
        OutboundJobRecord job = this.QueueJob(attempts: 1, attachment: null);

        await _sender.ProcessAccountAsync(_org, _account, default).ConfigureAwait(true);

        _ = _api.Received(1).SendTextAsync(Arg.Any<ZaloSession>(), "thread-9", "xin chào", Arg.Any<CancellationToken>());
        _ = _store.Received(1).CompleteOutboundJobAsync(_org, job.Id, "zalo-msg-1", Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(1, 30)]
    [InlineData(2, 120)]
    [InlineData(3, 600)]
    public async Task ZaloFailure_SchedulesRetry(int attempts, int seconds)
    {
        OutboundJobRecord job = this.QueueJob(attempts, attachment: null);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ZaloApiException("boom", 5));

        await _sender.ProcessAccountAsync(_org, _account, default).ConfigureAwait(true);

        DateTimeOffset expected = _time.GetUtcNow().AddSeconds(seconds);
        _ = _store.Received(1).FailOutboundJobAsync(_org, job.Id, "zalo_api_error", expected, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TransportFailure_SchedulesRetry_AndDoesNotStrandTheBatch()
    {
        OutboundJobRecord job = this.QueueJob(attempts: 1, attachment: null);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new System.Net.Http.HttpRequestException("down"));

        await _sender.ProcessAccountAsync(_org, _account, default).ConfigureAwait(true);

        _ = _store.Received(1).FailOutboundJobAsync(_org, job.Id, "transport_error", _time.GetUtcNow().AddSeconds(30), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ZaloFailure_AfterFourAttempts_FailsPermanently()
    {
        OutboundJobRecord job = this.QueueJob(attempts: 4, attachment: null);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ZaloApiException("boom", 5));

        await _sender.ProcessAccountAsync(_org, _account, default).ConfigureAwait(true);

        _ = _store.Received(1).FailOutboundJobAsync(_org, job.Id, "zalo_api_error", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AttachmentJob_FailsWithoutCallingZalo()
    {
        OutboundJobRecord job = this.QueueJob(attempts: 1, attachment: Guid.CreateVersion7());

        await _sender.ProcessAccountAsync(_org, _account, default).ConfigureAwait(true);

        _ = _store.Received(1).FailOutboundJobAsync(_org, job.Id, "attachment_not_supported_yet", null, Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendTextAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task AccountNotActive_FailsWithoutCallingZalo()
    {
        OutboundJobRecord job = this.QueueJob(attempts: 1, attachment: null);
        _ = _store.GetChannelAccountAsync(_org, _account, Arg.Any<CancellationToken>())
            .Returns(TestData.Account(_org, _account, ChannelAccountState.NeedsRelogin));

        await _sender.ProcessAccountAsync(_org, _account, default).ConfigureAwait(true);

        _ = _store.Received(1).FailOutboundJobAsync(_org, job.Id, "account_not_active", null, Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendTextAsync(default!, default!, default!, default);
    }

    private OutboundJobRecord QueueJob(int attempts, Guid? attachment)
    {
        OutboundJobRecord job = new()
        {
            OrganizationId = _org,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = _account,
            ConversationId = Guid.CreateVersion7(),
            MessageId = Guid.CreateVersion7(),
            State = OutboundJobState.Sending,
            Attempts = attempts,
        };
        _ = _store.ClaimOutboundJobsAsync(_org, _account, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns([job]);
        _ = _store.GetOutboundDispatchAsync(_org, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(job.Id, _account, job.ConversationId, job.MessageId, "thread-9", "xin chào", attachment));
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new ZaloSendResult("zalo-msg-1", "cli-1"));
        return job;
    }
}
