// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Satellites.TestDoubles;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Endpoints;

namespace Nx.Connector.Zalo.Tests;

/// <summary>A job addresses Zalo with the thread type of its conversation: group for a group, user for a direct conversation, never mixed.</summary>
public sealed class ZaloGroupOutboundTests
{
    private const string StoredKey = "organization/omni-media/group";
    private const string GroupThread = "group-9";
    private const string DirectThread = "thread-9";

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

    public ZaloGroupOutboundTests()
    {
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        _ = _sessions.GetSession(_account).Returns(TestData.Session(TestData.Material()));
        _ = _jobs.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new ZaloSendResult("zalo-msg-1", "cli-1"));
        _ = _api.SendImageAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(new ZaloSendResult("zalo-img-1", "cli-img-1"));
        _ = _api.SendQuoteAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<QuoteDispatch>(), Arg.Any<CancellationToken>())
            .Returns(new ZaloSendResult("zalo-quote-1", string.Empty));
    }

    [Theory]
    [InlineData(ChannelConversationKind.Group, GroupThread)]
    [InlineData(ChannelConversationKind.Direct, DirectThread)]
    public async Task Text_UsesTheThreadTypeOfTheConversation(ChannelConversationKind kind, string thread)
    {
        OutboundJobRecord job = this.Queue(kind, thread);
        ZaloThreadType expected = ZaloThreadTypes.ForConversation(kind == ChannelConversationKind.Group);
        ZaloThreadType other = ZaloThreadTypes.ForConversation(kind != ChannelConversationKind.Group);

        await this.Sender().ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _api.Received(1).SendTextAsync(Arg.Any<ZaloSession>(), thread, expected, "xin chào", Arg.Any<CancellationToken>());
        _ = _api.DidNotReceive().SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), other, Arg.Any<string>(), Arg.Any<CancellationToken>());
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, job.Id, "zalo-msg-1", "cli-1", Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(ChannelConversationKind.Group, GroupThread)]
    [InlineData(ChannelConversationKind.Direct, DirectThread)]
    public async Task Image_UsesTheThreadTypeOfTheConversation(ChannelConversationKind kind, string thread)
    {
        OutboundJobRecord job = this.Queue(kind, thread, withAttachment: true);
        ZaloThreadType expected = ZaloThreadTypes.ForConversation(kind == ChannelConversationKind.Group);
        ZaloThreadType other = ZaloThreadTypes.ForConversation(kind != ChannelConversationKind.Group);

        await this.Sender(blobs: true).ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _api.Received(1).SendImageAsync(Arg.Any<ZaloSession>(), thread, expected, Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
        _ = _api.DidNotReceive().SendImageAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), other, Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>());
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, job.Id, "zalo-img-1", "cli-img-1", Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(ChannelConversationKind.Group, GroupThread)]
    [InlineData(ChannelConversationKind.Direct, DirectThread)]
    public async Task Quote_UsesTheThreadTypeOfTheConversation(ChannelConversationKind kind, string thread)
    {
        OutboundJobRecord job = this.Queue(kind, thread, quoted: true);
        ZaloThreadType expected = ZaloThreadTypes.ForConversation(kind == ChannelConversationKind.Group);
        ZaloThreadType other = ZaloThreadTypes.ForConversation(kind != ChannelConversationKind.Group);

        await this.Sender().ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _api.Received(1).SendQuoteAsync(Arg.Any<ZaloSession>(), thread, expected, "xin chào", Arg.Any<QuoteDispatch>(), Arg.Any<CancellationToken>());
        _ = _api.DidNotReceive().SendQuoteAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), other, Arg.Any<string>(), Arg.Any<QuoteDispatch>(), Arg.Any<CancellationToken>());
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, job.Id, "zalo-quote-1", string.Empty, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(ChannelConversationKind.Group, GroupThread)]
    [InlineData(ChannelConversationKind.Direct, DirectThread)]
    public async Task Reaction_UsesTheThreadTypeOfTheConversation(ChannelConversationKind kind, string thread)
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
            Kind = OutboundJobKind.React,
            Reaction = Reaction.Heart,
        };
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([job]);
        _ = _actions.GetActionDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new ActionDispatch(job.Id, job.MessageId, thread, "msg-1", "cli-1", Reaction.Heart, kind));
        ZaloThreadType expected = ZaloThreadTypes.ForConversation(kind == ChannelConversationKind.Group);
        ZaloThreadType other = ZaloThreadTypes.ForConversation(kind != ChannelConversationKind.Group);

        await this.Sender().ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _api.Received(1).AddReactionAsync(Arg.Any<ZaloSession>(), thread, expected, "msg-1", "cli-1", Arg.Any<ZaloReactionType>(), Arg.Any<CancellationToken>());
        _ = _api.DidNotReceive().AddReactionAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), other, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<ZaloReactionType>(), Arg.Any<CancellationToken>());
        _ = _actions.Received(1).CompleteActionJobAsync(_organization, job.Id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Text_ToAnUndefinedConversationKind_FailsGroupNotSupported_WithoutAnyZaloCall()
    {
        OutboundJobRecord job = this.Queue((ChannelConversationKind)9, GroupThread);

        await this.Sender().ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "group_not_supported", null, Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendTextAsync(default!, default!, default, default!, default);
        _ = _api.DidNotReceiveWithAnyArgs().SendQuoteAsync(default!, default!, default, default!, default!, default);
        _ = _jobs.DidNotReceiveWithAnyArgs().MarkOutboundSendStartedAsync(default, default, default);
    }

    [Fact]
    public async Task Reaction_OnAnUndefinedConversationKind_FailsGroupNotSupported_WithoutAnyZaloCall()
    {
        OutboundJobRecord job = NewJob(_organization, _account) with { Kind = OutboundJobKind.React, Reaction = Reaction.Heart };
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([job]);
        _ = _actions.GetActionDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new ActionDispatch(job.Id, job.MessageId, GroupThread, "msg-1", "cli-1", Reaction.Heart, (ChannelConversationKind)9));

        await this.Sender().ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "group_not_supported", null, Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().AddReactionAsync(default!, default!, default, default!, default!, default, default);
        _ = _jobs.DidNotReceiveWithAnyArgs().MarkOutboundSendStartedAsync(default, default, default);
    }

    [Fact]
    public async Task GroupAndDirectJobsOfOneAccount_AreSeparatedByTheMinimumInterval()
    {
        TimeSpan interval = TimeSpan.FromSeconds(5);
        OutboundJobRecord group = NewJob(_organization, _account);
        OutboundJobRecord direct = NewJob(_organization, _account);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([group, direct]);
        _ = _jobs.GetOutboundDispatchAsync(_organization, group.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(group.Id, _account, group.ConversationId, group.MessageId, GroupThread, "nhóm", null, Kind: ChannelConversationKind.Group));
        _ = _jobs.GetOutboundDispatchAsync(_organization, direct.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(direct.Id, _account, direct.ConversationId, direct.MessageId, DirectThread, "riêng", null, Kind: ChannelConversationKind.Direct));
        List<DateTimeOffset> sentAt = [];
        _ = _api.SendTextAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                lock (sentAt)
                {
                    sentAt.Add(_time.GetUtcNow());
                }

                return new ZaloSendResult("m", "c");
            });
        ZaloOutboundSender sender = new(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, interval, NullLogger.Instance);

        Task run = sender.ProcessAccountAsync(_organization, _account, default);
        for (int i = 0; i < 200 && !run.IsCompleted; i++)
        {
            await Task.Delay(5).ConfigureAwait(true);
            _time.Advance(TimeSpan.FromSeconds(1));
        }

        await run.ConfigureAwait(true);

        Assert.Equal(2, sentAt.Count);
        Assert.True(sentAt[1] - sentAt[0] >= interval, "A group and a direct job of one account must respect the per-account pacing.");
    }

    private static OutboundJobRecord NewJob(OrganizationId organization, Guid account)
        => new()
        {
            OrganizationId = organization,
            Id = Guid.CreateVersion7(),
            ChannelAccountId = account,
            ConversationId = Guid.CreateVersion7(),
            MessageId = Guid.CreateVersion7(),
            State = OutboundJobState.Sending,
            Attempts = 1,
        };

    private ZaloOutboundSender Sender(bool blobs = false)
    {
        if (!blobs)
        {
            return new ZaloOutboundSender(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, TimeSpan.Zero, NullLogger.Instance);
        }

        FakeBlobStore store = new();
        store.Objects[StoredKey] = (MediaBytes.Png, "image/png");
        return new ZaloOutboundSender(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, TimeSpan.Zero, NullLogger.Instance, store);
    }

    private OutboundJobRecord Queue(ChannelConversationKind kind, string thread, bool withAttachment = false, bool quoted = false)
    {
        OutboundJobRecord job = NewJob(_organization, _account);
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([job]);
        _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(
                job.Id,
                _account,
                job.ConversationId,
                job.MessageId,
                thread,
                "xin chào",
                withAttachment ? Guid.CreateVersion7() : null,
                quoted ? Guid.CreateVersion7() : null,
                Kind: kind));
        if (withAttachment)
        {
            _ = _media.GetOutboundAttachmentAsync(_organization, job.Id, Arg.Any<CancellationToken>())
                .Returns(new OutboundAttachment(StoredKey, "a.png", "image/png", 1024));
        }

        if (quoted)
        {
            _ = _jobs.GetQuoteDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
                .Returns(new QuoteDispatch(job.Id, thread, "msg-q", "cli-q", "uid-member", "câu hỏi gốc", 1_766_000_000_000));
        }

        return job;
    }
}
