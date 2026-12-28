// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Tests;

/// <summary>A group text job with stored mentions is sent through the mention-capable call; every other job never reads them.</summary>
public sealed class ZaloMentionOutboundTests
{
    private const string GroupThread = "group-9";
    private const string Body = "@Lan @Nam xin chào";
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
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero));
    private readonly ZaloSession _session = TestData.Session(TestData.Material());

    public ZaloMentionOutboundTests()
    {
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        _ = _sessions.GetSession(_account).Returns(_session);
        _ = _jobs.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new ZaloSendResult("plain-1", "plain-c1"));
        _ = _api.SendMentionTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<ZaloMention>>(), Arg.Any<CancellationToken>())
            .Returns(new ZaloSendResult("m1", "c1"));
        _ = _api.SendImageAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new ZaloSendResult("img-1", "img-c1"));
        _ = _api.SendQuoteAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<QuoteDispatch>(), Arg.Any<CancellationToken>())
            .Returns(new ZaloSendResult("q-1", string.Empty));
    }

    [Fact]
    public async Task GroupText_WithMentions_UsesSendMentionTextAsync_WithTheSameSession_ThreadType_AndExactMentions()
    {
        OutboundJobRecord job = this.Queue(ChannelConversationKind.Group, GroupThread);
        _ = _jobs.GetOutboundMentionsAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns([new ChannelMention("uid-1", 0, 4), new ChannelMention("uid-2", 5, 4)]);
        IReadOnlyList<ZaloMention>? captured = null;
        ZaloSession? usedSession = null;
        _ = _api.SendMentionTextAsync(Arg.Do<ZaloSession>(s => usedSession = s), GroupThread, ZaloThreadType.Group, Body, Arg.Do<IReadOnlyList<ZaloMention>>(m => captured = m), Arg.Any<CancellationToken>())
            .Returns(new ZaloSendResult("m1", "c1"));

        await this.Sender().ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.Equal([new ZaloMention("uid-1", 0, 4, false), new ZaloMention("uid-2", 5, 4, false)], captured);
        Assert.Same(_session, usedSession);
        _ = _api.Received(1).SendMentionTextAsync(Arg.Any<ZaloSession>(), GroupThread, ZaloThreadType.Group, Body, Arg.Any<IReadOnlyList<ZaloMention>>(), Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendTextAsync(default!, default!, default, default!, default);
    }

    [Fact]
    public async Task GroupText_WithoutMentions_UsesPlainSendTextAsync()
    {
        OutboundJobRecord job = this.Queue(ChannelConversationKind.Group, GroupThread);
        _ = _jobs.GetOutboundMentionsAsync(_organization, job.Id, Arg.Any<CancellationToken>()).Returns([]);

        await this.Sender().ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _api.Received(1).SendTextAsync(Arg.Any<ZaloSession>(), GroupThread, ZaloThreadType.Group, Body, Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendMentionTextAsync(default!, default!, default, default!, default!, default);
    }

    [Fact]
    public async Task DirectText_NeverReadsMentions()
    {
        _ = this.Queue(ChannelConversationKind.Direct, "thread-9");

        await this.Sender().ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.DidNotReceiveWithAnyArgs().GetOutboundMentionsAsync(default, default, default);
        _ = _api.DidNotReceiveWithAnyArgs().SendMentionTextAsync(default!, default!, default, default!, default!, default);
    }

    [Fact]
    public async Task GroupImage_NeverReadsMentions()
    {
        _ = this.Queue(ChannelConversationKind.Group, GroupThread, withAttachment: true);

        await this.Sender().ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.DidNotReceiveWithAnyArgs().GetOutboundMentionsAsync(default, default, default);
        _ = _api.DidNotReceiveWithAnyArgs().SendMentionTextAsync(default!, default!, default, default!, default!, default);
    }

    [Fact]
    public async Task GroupQuote_NeverReadsMentions()
    {
        _ = this.Queue(ChannelConversationKind.Group, GroupThread, quoted: true);

        await this.Sender().ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.DidNotReceiveWithAnyArgs().GetOutboundMentionsAsync(default, default, default);
        _ = _api.Received(1).SendQuoteAsync(Arg.Any<ZaloSession>(), GroupThread, ZaloThreadType.Group, Body, Arg.Any<QuoteDispatch>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(-1, 4)]
    [InlineData(0, 1)]
    public async Task MentionSpanOutsideTheBody_FailsPermanently_WithoutCallingZalo(int offset, int length)
    {
        OutboundJobRecord job = this.Queue(ChannelConversationKind.Group, GroupThread);
        _ = _jobs.GetOutboundMentionsAsync(_organization, job.Id, Arg.Any<CancellationToken>()).Returns([new ChannelMention("uid-1", offset, length)]);

        await this.Sender().ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "mention_span_invalid", null, Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendMentionTextAsync(default!, default!, default, default!, default!, default);
        _ = _api.DidNotReceiveWithAnyArgs().SendTextAsync(default!, default!, default, default!, default);
    }

    [Fact]
    public async Task MentionSend_TimeoutKeepsTheUnknownOutcomeRule()
    {
        OutboundJobRecord job = this.Queue(ChannelConversationKind.Group, GroupThread);
        _ = _jobs.GetOutboundMentionsAsync(_organization, job.Id, Arg.Any<CancellationToken>()).Returns([new ChannelMention("uid-1", 0, 4)]);
        TaskCompletionSource began = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = _api.SendMentionTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<ZaloMention>>(), Arg.Any<CancellationToken>())
            .Returns(call => HangAsync(began, call.Arg<CancellationToken>()));
        ZaloOutboundSender sender = new(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, TimeSpan.Zero, NullLogger.Instance, callTimeout: TimeSpan.FromSeconds(30));

        Task run = sender.ProcessAccountAsync(_organization, _account, default);
        await began.Task.WaitAsync(s_wait).ConfigureAwait(true);
        _time.Advance(TimeSpan.FromSeconds(30));
        await run.WaitAsync(s_wait).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "send_outcome_unknown", null, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MentionSend_ZaloApiException_IsRetryable()
    {
        OutboundJobRecord job = this.Queue(ChannelConversationKind.Group, GroupThread);
        _ = _jobs.GetOutboundMentionsAsync(_organization, job.Id, Arg.Any<CancellationToken>()).Returns([new ChannelMention("uid-1", 0, 4)]);
        _ = _api.SendMentionTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<ZaloMention>>(), Arg.Any<CancellationToken>())
            .Returns<Task<ZaloSendResult>>(_ => throw new ZaloApiException("boom", 5));

        await this.Sender().ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "zalo_api_error", Arg.Is<DateTimeOffset?>(d => d.HasValue), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MentionSend_Completes_WithTheMessageAndClientMessageIds()
    {
        OutboundJobRecord job = this.Queue(ChannelConversationKind.Group, GroupThread);
        _ = _jobs.GetOutboundMentionsAsync(_organization, job.Id, Arg.Any<CancellationToken>()).Returns([new ChannelMention("uid-1", 0, 4)]);

        await this.Sender().ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, job.Id, "m1", "c1", Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MentionSend_AnyOutcome_LogsNoMentionedIdOrBody(bool providerFails)
    {
        OutboundJobRecord job = this.Queue(ChannelConversationKind.Group, GroupThread);
        _ = _jobs.GetOutboundMentionsAsync(_organization, job.Id, Arg.Any<CancellationToken>()).Returns([new ChannelMention("uid-secret", 0, 4)]);
        if (providerFails)
        {
            _ = _api.SendMentionTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<IReadOnlyList<ZaloMention>>(), Arg.Any<CancellationToken>())
                .Returns<Task<ZaloSendResult>>(_ => throw new ZaloApiException("boom", 5));
        }

        CapturingLogger logger = new();
        ZaloOutboundSender sender = new(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, TimeSpan.Zero, logger);

        await sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        Assert.NotEmpty(logger.Lines);
        foreach (string line in logger.Lines)
        {
            Assert.DoesNotContain("uid-secret", line, StringComparison.Ordinal);
            Assert.DoesNotContain(Body, line, StringComparison.Ordinal);
        }
    }

    private static async Task<ZaloSendResult> HangAsync(TaskCompletionSource began, CancellationToken ct)
    {
        _ = began.TrySetResult();
        await Task.Delay(Timeout.InfiniteTimeSpan, ct).ConfigureAwait(false);
        return new ZaloSendResult("never", "never");
    }

    private ZaloOutboundSender Sender()
    {
        FakeBlobStore store = new();
        store.Objects["organization/omni-media/group"] = (MediaBytes.Png, "image/png");
        return new ZaloOutboundSender(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, TimeSpan.Zero, NullLogger.Instance, store);
    }

    private OutboundJobRecord Queue(ChannelConversationKind kind, string thread, bool withAttachment = false, bool quoted = false)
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
            .Returns(new OutboundDispatch(job.Id, _account, job.ConversationId, job.MessageId, thread, Body, withAttachment ? Guid.CreateVersion7() : null, quoted ? Guid.CreateVersion7() : null, Kind: kind));
        if (withAttachment)
        {
            _ = _media.GetOutboundAttachmentAsync(_organization, job.Id, Arg.Any<CancellationToken>())
                .Returns(new OutboundAttachment("organization/omni-media/group", "a.png", "image/png", 1024));
        }

        if (quoted)
        {
            _ = _jobs.GetQuoteDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
                .Returns(new QuoteDispatch(job.Id, thread, "msg-q", "cli-q", "uid-member", "câu hỏi gốc", 1_766_000_000_000));
        }

        return job;
    }

    private sealed class CapturingLogger : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this.Lines.Add(formatter(state, exception));
    }
}
