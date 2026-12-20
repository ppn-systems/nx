// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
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

namespace Nx.Connector.Zalo.Tests;

/// <summary>A job whose conversation is a group never reaches Zalo: the group reply prompt has not landed.</summary>
public sealed class ZaloGroupOutboundRefusalTests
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
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
    private readonly ZaloOutboundSender _sender;

    public ZaloGroupOutboundRefusalTests()
    {
        _sender = new ZaloOutboundSender(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, TimeSpan.Zero, NullLogger.Instance);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        _ = _sessions.GetSession(_account).Returns(TestData.Session(TestData.Material()));
        _ = _jobs.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new ZaloSendResult("zalo-msg-1", "cli-1"));
    }

    [Fact]
    public async Task GroupSend_FailsWithGroupNotSupported_AndNeverCallsZalo()
    {
        OutboundJobRecord job = this.Queue(OutboundJobKind.Send, Reaction.None);
        _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(job.Id, _account, job.ConversationId, job.MessageId, "group-9", "xin chào", null, Kind: ChannelConversationKind.Group));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "group_not_supported", null, Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendTextAsync(default!, default!, default!, default);
        _ = _api.DidNotReceiveWithAnyArgs().SendImageAsync(default!, default!, default!, default!, default, default);
        _ = _api.DidNotReceiveWithAnyArgs().SendQuoteAsync(default!, default!, default!, default!, default);
    }

    [Fact]
    public async Task GroupReaction_FailsWithGroupNotSupported_AndNeverCallsZalo()
    {
        OutboundJobRecord job = this.Queue(OutboundJobKind.React, Reaction.Heart);
        _ = _actions.GetActionDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new ActionDispatch(job.Id, job.MessageId, "group-9", "msg-1", "cli-1", Reaction.Heart, ChannelConversationKind.Group));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "group_not_supported", null, Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().AddReactionAsync(default!, default!, default!, default!, default, default);
    }

    [Fact]
    public async Task DirectSend_StillSends()
    {
        OutboundJobRecord job = this.Queue(OutboundJobKind.Send, Reaction.None);
        _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(job.Id, _account, job.ConversationId, job.MessageId, "thread-9", "xin chào", null, Kind: ChannelConversationKind.Direct));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _api.Received(1).SendTextAsync(Arg.Any<ZaloSession>(), "thread-9", "xin chào", Arg.Any<CancellationToken>());
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, job.Id, "zalo-msg-1", "cli-1", Arg.Any<CancellationToken>());
    }

    private OutboundJobRecord Queue(OutboundJobKind kind, Reaction reaction)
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
            Kind = kind,
            Reaction = reaction,
        };
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([job]);
        return job;
    }
}
