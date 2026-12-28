// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Connector.Zalo.Commands;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Outbound;
using Nx.Connector.Zalo.Runtime;
using Nx.Connector.Zalo.Security;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Infrastructure.Omnichannel;
using Xunit;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;
using Zalo.Net.Endpoints;

namespace Nx.Connector.Zalo.Tests;

/// <summary>Quote, reaction and seen reach the matching Zalo.Net calls (fake <see cref="IZaloSessionApi"/> seam).</summary>
public sealed class ZaloMessageActionTests : IDisposable
{
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _account = Guid.CreateVersion7();
    private readonly IChannelAccountStore _accounts = Substitute.For<IChannelAccountStore>();
    private readonly IConnectorCommandStore _commands = Substitute.For<IConnectorCommandStore>();
    private readonly IOutboundJobStore _jobs = Substitute.For<IOutboundJobStore>();
    private readonly IMessageActionStore _actions = Substitute.For<IMessageActionStore>();
    private readonly IMessageStateStore _states = Substitute.For<IMessageStateStore>();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly IZaloSessionProvider _sessions = Substitute.For<IZaloSessionProvider>();
    private readonly IZaloSessionApi _api = Substitute.For<IZaloSessionApi>();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly ZaloOutboundSender _sender;
    private readonly SessionMaterialProtector _protector = new(TestData.NewKey());

    public ZaloMessageActionTests()
    {
        _sender = new ZaloOutboundSender(_jobs, _actions, _states, _accounts, _media, _sessions, _api, _time, TimeSpan.Zero, NullLogger.Instance);
        _ = _accounts.GetChannelAccountAsync(_organization, _account, Arg.Any<CancellationToken>()).Returns(TestData.Account(_organization, _account));
        _ = _sessions.GetSession(_account).Returns(TestData.Session(TestData.Material()));
        _ = _jobs.MarkOutboundSendStartedAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(true);
    }

    public void Dispose() => _protector.Dispose();

    [Fact]
    public async Task QuoteJob_CallsQuoteApiWithBothQuotedIds_AndStoresCliId()
    {
        Guid quotedId = Guid.CreateVersion7();
        OutboundJobRecord job = this.Queue(OutboundJobKind.Send, Reaction.None);
        _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(job.Id, _account, job.ConversationId, job.MessageId, "thread-9", "trả lời", null, quotedId));
        QuoteDispatch quote = new(job.Id, "thread-9", "msg-q", "cli-q", "uid-customer", "câu hỏi gốc", 1_766_000_000_000);
        _ = _jobs.GetQuoteDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>()).Returns(quote);
        _ = _api.SendQuoteAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<QuoteDispatch>(), Arg.Any<CancellationToken>())
            .Returns(new ZaloSendResult("zalo-out-1", "cli-out-1"));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _api.Received(1).SendQuoteAsync(
            Arg.Any<ZaloSession>(),
            "thread-9",
            Arg.Any<ZaloThreadType>(),
            "trả lời",
            Arg.Is<QuoteDispatch>(q => q.QuotedProviderMessageId == "msg-q" && q.QuotedProviderCliMessageId == "cli-q" && q.QuotedSenderUid == "uid-customer"),
            Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendTextAsync(default!, default!, default, default!, default);
        _ = _jobs.Received(1).CompleteOutboundJobAsync(_organization, job.Id, "zalo-out-1", "cli-out-1", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task QuoteJob_WithoutUsableQuoteTarget_FailsPermanently_WithoutSending()
    {
        OutboundJobRecord job = this.Queue(OutboundJobKind.Send, Reaction.None);
        _ = _jobs.GetOutboundDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new OutboundDispatch(job.Id, _account, job.ConversationId, job.MessageId, "thread-9", "trả lời", null, Guid.CreateVersion7()));
        _ = _jobs.GetQuoteDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>()).Returns((QuoteDispatch?)null);

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "quote_target_not_found", null, Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().SendQuoteAsync(default!, default!, default, default!, default!, default);
    }

    [Theory]
    [InlineData(Reaction.Like, ZaloReactionType.Like)]
    [InlineData(Reaction.Heart, ZaloReactionType.Heart)]
    [InlineData(Reaction.Haha, ZaloReactionType.Haha)]
    [InlineData(Reaction.Wow, ZaloReactionType.Wow)]
    [InlineData(Reaction.Cry, ZaloReactionType.Cry)]
    [InlineData(Reaction.Angry, ZaloReactionType.Angry)]
    public async Task ReactJob_CallsReactionApiWithMappedType_AndSetsAgentReaction(Reaction reaction, ZaloReactionType expected)
    {
        OutboundJobRecord job = this.Queue(OutboundJobKind.React, reaction);
        _ = _actions.GetActionDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new ActionDispatch(job.Id, job.MessageId, "thread-9", "msg-1", "cli-1", reaction));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _api.Received(1).AddReactionAsync(Arg.Any<ZaloSession>(), "thread-9", Arg.Any<ZaloThreadType>(), "msg-1", "cli-1", expected, Arg.Any<CancellationToken>());
        _ = _states.Received(1).SetReactionAsync(_organization, job.MessageId, reaction, false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReactJob_WithNoneReaction_FailsPermanently_WithoutCallingZalo()
    {
        OutboundJobRecord job = this.Queue(OutboundJobKind.React, Reaction.None);
        _ = _actions.GetActionDispatchAsync(_organization, job.Id, Arg.Any<CancellationToken>())
            .Returns(new ActionDispatch(job.Id, job.MessageId, "thread-9", "msg-1", "cli-1", Reaction.None));

        await _sender.ProcessAccountAsync(_organization, _account, default).ConfigureAwait(true);

        _ = _jobs.Received(1).FailOutboundJobAsync(_organization, job.Id, "reaction_not_supported", null, Arg.Any<CancellationToken>());
        _ = _api.DidNotReceiveWithAnyArgs().AddReactionAsync(default!, default!, default, default!, default!, default, default);
    }

    [Fact]
    public async Task ExpiredSeenCommand_MakesNoProviderCall()
    {
        ConnectorCommandRecord command = this.Command(ConnectorCommandKind.Seen, "{\"threadId\":\"thread-9\",\"msgId\":\"msg-77\"}", _time.GetUtcNow().AddSeconds(-1));
        ZaloCommandProcessor processor = this.Processor(command);

        await processor.ProcessOrganizationAsync(_organization, default).ConfigureAwait(true);
        await processor.WhenIdleAsync().ConfigureAwait(true);

        _ = _api.DidNotReceiveWithAnyArgs().SendSeenAsync(default!, default!, default, default!, default);
        _ = _commands.Received(1).UpdateConnectorCommandAsync(_organization, command.Id, ConnectorCommandState.Expired, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SeenCommand_CallsSeenOnce_WithoutRetryOnFailure()
    {
        ConnectorCommandRecord seen = this.Command(ConnectorCommandKind.Seen, "{\"threadId\":\"thread-9\",\"msgId\":\"msg-77\"}", _time.GetUtcNow().AddSeconds(10));
        _ = _api.SendSeenAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ZaloApiException("boom", 5));
        ZaloCommandProcessor processor = this.Processor(seen);

        await processor.ProcessOrganizationAsync(_organization, default).ConfigureAwait(true);
        await processor.WhenIdleAsync().ConfigureAwait(true);

        _ = _api.Received(1).SendSeenAsync(Arg.Any<ZaloSession>(), "thread-9", ZaloThreadTypes.ForConversation(false), "msg-77", Arg.Any<CancellationToken>());
        _ = _commands.Received(1).UpdateConnectorCommandAsync(_organization, seen.Id, ConnectorCommandState.Failed, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    private const string RecallJson = "{\"threadId\":\"thread-9\",\"msgId\":\"msg-77\",\"cliMsgId\":\"cli-77\"}";

    [Fact]
    public async Task RecallCommand_CallsUndoOnce_ThenMarksMessageRecalledByProviderId()
    {
        ConnectorCommandRecord recall = this.Command(ConnectorCommandKind.Recall, RecallJson, _time.GetUtcNow().AddSeconds(60));
        ZaloCommandProcessor processor = this.Processor(recall);

        await processor.ProcessOrganizationAsync(_organization, default).ConfigureAwait(true);
        await processor.WhenIdleAsync().ConfigureAwait(true);

        _ = _api.Received(1).UndoMessageAsync(Arg.Any<ZaloSession>(), "thread-9", ZaloThreadTypes.ForConversation(false), "msg-77", "cli-77", Arg.Any<CancellationToken>());
        _ = _states.Received(1).MarkRecalledByProviderIdAsync(_organization, _account, "thread-9", "msg-77", _time.GetUtcNow(), Arg.Any<CancellationToken>());
        _ = _commands.Received(1).UpdateConnectorCommandAsync(_organization, recall.Id, ConnectorCommandState.Succeeded, Arg.Is<string>(r => r.Contains("recalled", StringComparison.Ordinal)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecallCommand_WhenZaloRefuses_DoesNotMarkRecalled_AndFailsOnce()
    {
        ConnectorCommandRecord recall = this.Command(ConnectorCommandKind.Recall, RecallJson, _time.GetUtcNow().AddSeconds(60));
        _ = _api.UndoMessageAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), Arg.Any<ZaloThreadType>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new ZaloApiException("boom", 5));
        ZaloCommandProcessor processor = this.Processor(recall);

        await processor.ProcessOrganizationAsync(_organization, default).ConfigureAwait(true);
        await processor.WhenIdleAsync().ConfigureAwait(true);

        _ = _api.Received(1).UndoMessageAsync(Arg.Any<ZaloSession>(), "thread-9", ZaloThreadTypes.ForConversation(false), "msg-77", "cli-77", Arg.Any<CancellationToken>());
        _ = _states.DidNotReceiveWithAnyArgs().MarkRecalledByProviderIdAsync(default, default, default!, default!, default, default);
        _ = _commands.Received(1).UpdateConnectorCommandAsync(_organization, recall.Id, ConnectorCommandState.Failed, Arg.Is<string>(r => r.Contains("provider_error", StringComparison.Ordinal)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExpiredRecallCommand_MakesNoProviderCall()
    {
        ConnectorCommandRecord recall = this.Command(ConnectorCommandKind.Recall, RecallJson, _time.GetUtcNow().AddSeconds(-1));
        ZaloCommandProcessor processor = this.Processor(recall);

        await processor.ProcessOrganizationAsync(_organization, default).ConfigureAwait(true);
        await processor.WhenIdleAsync().ConfigureAwait(true);

        _ = _api.DidNotReceiveWithAnyArgs().UndoMessageAsync(default!, default!, default, default!, default!, default);
        _ = _commands.Received(1).UpdateConnectorCommandAsync(_organization, recall.Id, ConnectorCommandState.Expired, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecallCommand_WithoutCliMsgId_FailsInvalidRequest_WithoutProviderCall()
    {
        ConnectorCommandRecord recall = this.Command(ConnectorCommandKind.Recall, "{\"threadId\":\"thread-9\",\"msgId\":\"msg-77\"}", _time.GetUtcNow().AddSeconds(60));
        ZaloCommandProcessor processor = this.Processor(recall);

        await processor.ProcessOrganizationAsync(_organization, default).ConfigureAwait(true);
        await processor.WhenIdleAsync().ConfigureAwait(true);

        _ = _api.DidNotReceiveWithAnyArgs().UndoMessageAsync(default!, default!, default, default!, default!, default);
        _ = _commands.Received(1).UpdateConnectorCommandAsync(_organization, recall.Id, ConnectorCommandState.Failed, Arg.Is<string>(r => r.Contains("invalid_request", StringComparison.Ordinal)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecallCommand_WithoutSession_FailsAccountNotActive()
    {
        ConnectorCommandRecord recall = this.Command(ConnectorCommandKind.Recall, RecallJson, _time.GetUtcNow().AddSeconds(60));
        _ = _sessions.GetSession(_account).Returns((ZaloSession?)null);
        ZaloCommandProcessor processor = this.Processor(recall);

        await processor.ProcessOrganizationAsync(_organization, default).ConfigureAwait(true);
        await processor.WhenIdleAsync().ConfigureAwait(true);

        _ = _api.DidNotReceiveWithAnyArgs().UndoMessageAsync(default!, default!, default, default!, default!, default);
        _ = _commands.Received(1).UpdateConnectorCommandAsync(_organization, recall.Id, ConnectorCommandState.Failed, Arg.Is<string>(r => r.Contains("account_not_active", StringComparison.Ordinal)), Arg.Any<CancellationToken>());
    }

    private async Task RunAsync(ConnectorCommandKind kind, string json)
    {
        ConnectorCommandRecord command = this.Command(kind, json, _time.GetUtcNow().AddSeconds(60));
        _lastCommand = command;
        ZaloCommandProcessor processor = this.Processor(command);
        await processor.ProcessOrganizationAsync(_organization, default).ConfigureAwait(true);
        await processor.WhenIdleAsync().ConfigureAwait(true);
    }

    private ConnectorCommandRecord? _lastCommand;

    private void AssertFailed(string reason)
        => _ = _commands.Received(1).UpdateConnectorCommandAsync(_organization, _lastCommand!.Id, ConnectorCommandState.Failed, Arg.Is<string>(r => r.Contains(reason, StringComparison.Ordinal)), Arg.Any<CancellationToken>());

    [Fact]
    public async Task RecallCommand_WithGroupKind_UndoesWithTheGroupThreadType_ThenMarksRecalled()
    {
        await this.RunAsync(ConnectorCommandKind.Recall, "{\"threadId\":\"group-9\",\"msgId\":\"msg-77\",\"cliMsgId\":\"cli-77\",\"kind\":1}").ConfigureAwait(true);

        _ = _api.Received(1).UndoMessageAsync(Arg.Any<ZaloSession>(), "group-9", ZaloThreadTypes.ForConversation(true), "msg-77", "cli-77", Arg.Any<CancellationToken>());
        _ = _api.DidNotReceive().UndoMessageAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), ZaloThreadTypes.ForConversation(false), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        _ = _states.Received(1).MarkRecalledByProviderIdAsync(_organization, _account, "group-9", "msg-77", _time.GetUtcNow(), Arg.Any<CancellationToken>());
        _ = _commands.Received(1).UpdateConnectorCommandAsync(_organization, _lastCommand!.Id, ConnectorCommandState.Succeeded, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecallCommand_WithDirectKind_UndoesWithTheUserThreadType()
    {
        await this.RunAsync(ConnectorCommandKind.Recall, "{\"threadId\":\"thread-9\",\"msgId\":\"msg-77\",\"cliMsgId\":\"cli-77\",\"kind\":0}").ConfigureAwait(true);

        _ = _api.Received(1).UndoMessageAsync(Arg.Any<ZaloSession>(), "thread-9", ZaloThreadTypes.ForConversation(false), "msg-77", "cli-77", Arg.Any<CancellationToken>());
        _ = _api.DidNotReceive().UndoMessageAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), ZaloThreadTypes.ForConversation(true), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecallCommand_WithoutKind_IsTreatedAsDirect_NeverGroup()
    {
        await this.RunAsync(ConnectorCommandKind.Recall, RecallJson).ConfigureAwait(true);

        _ = _api.Received(1).UndoMessageAsync(Arg.Any<ZaloSession>(), "thread-9", ZaloThreadTypes.ForConversation(false), "msg-77", "cli-77", Arg.Any<CancellationToken>());
        _ = _api.DidNotReceive().UndoMessageAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), ZaloThreadTypes.ForConversation(true), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RecallCommand_WithUndefinedKind_FailsGroupNotSupported_WithoutProviderCall()
    {
        await this.RunAsync(ConnectorCommandKind.Recall, "{\"threadId\":\"thread-9\",\"msgId\":\"msg-77\",\"cliMsgId\":\"cli-77\",\"kind\":9}").ConfigureAwait(true);

        _ = _api.DidNotReceiveWithAnyArgs().UndoMessageAsync(default!, default!, default, default!, default!, default);
        _ = _states.DidNotReceiveWithAnyArgs().MarkRecalledByProviderIdAsync(default, default, default!, default!, default, default);
        this.AssertFailed("group_not_supported");
    }

    [Fact]
    public async Task RecallCommand_WithNonNumericKind_FailsInvalidRequest()
    {
        await this.RunAsync(ConnectorCommandKind.Recall, "{\"threadId\":\"thread-9\",\"msgId\":\"msg-77\",\"cliMsgId\":\"cli-77\",\"kind\":\"group\"}").ConfigureAwait(true);

        _ = _api.DidNotReceiveWithAnyArgs().UndoMessageAsync(default!, default!, default, default!, default!, default);
        this.AssertFailed("invalid_request");
    }

    [Fact]
    public async Task SeenCommand_WithGroupKind_SendsSeenWithTheGroupThreadType()
    {
        await this.RunAsync(ConnectorCommandKind.Seen, "{\"threadId\":\"group-9\",\"msgId\":\"msg-77\",\"kind\":1}").ConfigureAwait(true);

        _ = _api.Received(1).SendSeenAsync(Arg.Any<ZaloSession>(), "group-9", ZaloThreadTypes.ForConversation(true), "msg-77", Arg.Any<CancellationToken>());
        _ = _api.DidNotReceive().SendSeenAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), ZaloThreadTypes.ForConversation(false), Arg.Any<string>(), Arg.Any<CancellationToken>());
        _ = _commands.Received(1).UpdateConnectorCommandAsync(_organization, _lastCommand!.Id, ConnectorCommandState.Succeeded, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SeenCommand_WithUndefinedKind_FailsGroupNotSupported_WithoutProviderCall()
    {
        await this.RunAsync(ConnectorCommandKind.Seen, "{\"threadId\":\"group-9\",\"msgId\":\"msg-77\",\"kind\":9}").ConfigureAwait(true);

        _ = _api.DidNotReceiveWithAnyArgs().SendSeenAsync(default!, default!, default, default!, default);
        this.AssertFailed("group_not_supported");
    }

    [Fact]
    public async Task SeenCommand_WithDirectKind_UsesTheUserThreadType()
    {
        await this.RunAsync(ConnectorCommandKind.Seen, "{\"threadId\":\"thread-9\",\"msgId\":\"msg-77\",\"kind\":0}").ConfigureAwait(true);

        _ = _api.Received(1).SendSeenAsync(Arg.Any<ZaloSession>(), "thread-9", ZaloThreadTypes.ForConversation(false), "msg-77", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SeenCommand_WithoutKind_IsTreatedAsDirect_NeverGroup()
    {
        await this.RunAsync(ConnectorCommandKind.Seen, "{\"threadId\":\"thread-9\",\"msgId\":\"msg-77\"}").ConfigureAwait(true);

        _ = _api.Received(1).SendSeenAsync(Arg.Any<ZaloSession>(), "thread-9", ZaloThreadTypes.ForConversation(false), "msg-77", Arg.Any<CancellationToken>());
        _ = _api.DidNotReceive().SendSeenAsync(Arg.Any<ZaloSession>(), Arg.Any<string>(), ZaloThreadTypes.ForConversation(true), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void ThreadActionRequest_DeserialisesOlderPayloadWithoutKindAsDirect()
    {
        ThreadActionRequest? request = JsonSerializer.Deserialize("{\"threadId\":\"t\",\"msgId\":\"m\"}", OmnichannelPayloadJsonContext.Default.ThreadActionRequest);

        Assert.NotNull(request);
        Assert.Equal(ChannelConversationKind.Direct, request.Kind);
    }

    [Fact]
    public void InboundMapper_DoesNotEmitRecallOrReactionPayloads_BecauseZaloNetDoesNotSurfaceThem()
    {
        // Zalo.Net raises MessageReceived and StatusChanged only; customer undo and reaction events are not surfaced, so
        // every mapped payload is an ordinary message (the neutral shape).
        ZaloMessageEvent message = new(
            "m1", "c1", "webchat", "uid", "me", "Khách", "uid", ZaloThreadType.User, "1766000000000", "xin chào", [], false, "{}", [], false);

        Nx.Infrastructure.Omnichannel.InboundEventPayload? payload = Nx.Connector.Zalo.Inbound.ZaloInboundMapper.ToPayload(message);

        Assert.NotNull(payload);
        Assert.Equal(Nx.Infrastructure.Omnichannel.InboundEventPayload.CurrentVersion, payload.V);
        Assert.Equal("c1", payload.ClientMessageId);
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
        _ = _jobs.ClaimOutboundJobsAsync(_organization, _account, Arg.Any<OutboundTakeBack>(), Arg.Is<int>(static n => n > 0), Arg.Any<CancellationToken>()).Returns([job]);
        return job;
    }

    private ConnectorCommandRecord Command(ConnectorCommandKind kind, string json, DateTimeOffset expiresAt)
        => new()
        {
            OrganizationId = _organization,
            Id = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            ChannelAccountId = _account,
            Kind = kind,
            State = ConnectorCommandState.Running,
            RequestedByMemberId = MemberId.NewVersion7(),
            ResultJson = json,
            ExpiresAt = expiresAt,
        };

    private ZaloCommandProcessor Processor(params ConnectorCommandRecord[] commands)
    {
        _ = _commands.ClaimConnectorCommandsAsync(_organization, ChannelKind.ZaloPersonal, Arg.Any<int>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).Returns(new ConnectorCommandClaim(commands, 0));
        return new ZaloCommandProcessor(
            _accounts,
            _commands,
            _states,
            Substitute.For<IZaloClientFactory>(),
            _api,
            _protector,
            Substitute.For<IZaloRuntimeController>(),
            _time,
            NullLogger.Instance,
            new ZaloHistoryCommandHandler(_commands, _api, _sessions, new Nx.Connector.Zalo.Inbound.ZaloInboundMapper(Substitute.For<IInboundEventStore>(), NullLogger.Instance, TestData.Recalls()), new ZaloMarkerAccountThrottle(), false, TimeSpan.FromSeconds(30), _time, NullLogger.Instance),
            _sessions);
    }
}
