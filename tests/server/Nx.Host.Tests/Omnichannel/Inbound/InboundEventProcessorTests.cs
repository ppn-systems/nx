// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Omnichannel.Contacts;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Inbound;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Application.Omnichannel.Inbound;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Omnichannel;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Inbound;

/// <summary>Classification of inbound event failures by <see cref="InboundEventProcessor"/> (no database).</summary>
public sealed class InboundEventProcessorTests
{
    private const string SecretText = "secret customer text";
    private const string ContactName = "Khách Hàng";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly IInboundEventStore _events = Substitute.For<IInboundEventStore>();
    private readonly IInboundMessageStore _inboundMessages = Substitute.For<IInboundMessageStore>();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly IConversationStore _conversations = Substitute.For<IConversationStore>();
    private readonly IChannelMessageStore _messages = Substitute.For<IChannelMessageStore>();
    // One substitute for both notifiers, so that "no call" assertions cover both.
    private readonly IConversationRealtimeNotifier _realtime = Substitute.For<IConversationRealtimeNotifier, IContactRealtimeNotifier>();

    private IContactRealtimeNotifier Contacts => (IContactRealtimeNotifier)this._realtime;
    private readonly IRoutingService _routing = Substitute.For<IRoutingService>();
    private readonly IInboxStore _inbox = Substitute.For<IInboxStore>();
    private readonly IInboundMessageFanOut _fanOut = Substitute.For<IInboundMessageFanOut>();
    private readonly Guid _conversationId = Guid.CreateVersion7();

    [Fact]
    public async Task Process_UnparseablePayload_DeadLettersImmediatelyWithTheParserCode()
    {
        InboundEventRecord inbound = Event(Payload(99, "chat.text"), attempts: 1);

        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.DeadLettered, outcome);
        await this._events.Received(1).DeadLetterInboundEventAsync(this._organization, inbound.Id, "unsupported_payload_version", Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._events.DidNotReceiveWithAnyArgs().ReleaseInboundEventAsync(default, default, default!, default, default).ConfigureAwait(true);
        Assert.Empty(this._fanOut.ReceivedCalls());
    }

    [Theory]
    [InlineData(1, 30)]
    [InlineData(4, 240)]
    public async Task Process_TransientApplyFailure_ReleasesWithTheScheduledDelayAndTheExceptionTypeName(int attempts, int expectedSeconds)
    {
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(SecretText));
        InboundEventRecord inbound = Event(Payload(InboundEventPayload.CurrentVersion, "chat.text"), attempts);

        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Failed, outcome);
        await this._events.Received(1).ReleaseInboundEventAsync(
            this._organization, inbound.Id, nameof(InvalidOperationException), TimeSpan.FromSeconds(expectedSeconds), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._events.DidNotReceiveWithAnyArgs().DeadLetterInboundEventAsync(default, default, default!, default).ConfigureAwait(true);
        Assert.DoesNotContain(
            this._events.ReceivedCalls().SelectMany(c => c.GetArguments()),
            a => a is string s && s.Contains(SecretText, StringComparison.Ordinal));
        Assert.Empty(this._fanOut.ReceivedCalls());
    }

    [Fact]
    public async Task Process_TransientFailureOnTheLastAttempt_DeadLettersAsRetryExhaustedWithTheTypeName()
    {
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(SecretText));
        InboundEventRecord inbound = Event(Payload(InboundEventPayload.CurrentVersion, "chat.text"), attempts: 50);

        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.DeadLettered, outcome);
        await this._events.Received(1).DeadLetterInboundEventAsync(this._organization, inbound.Id, "retry_exhausted:InvalidOperationException", Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._events.DidNotReceiveWithAnyArgs().ReleaseInboundEventAsync(default, default, default!, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_AttemptsAboveTheCeiling_DeadLettersWithoutTouchingTheStores()
    {
        InboundEventRecord inbound = Event(Payload(InboundEventPayload.CurrentVersion, "chat.text"), attempts: 51);

        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.DeadLettered, outcome);
        await this._events.Received(1).DeadLetterInboundEventAsync(this._organization, inbound.Id, "retry_exhausted", Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Empty(this._inboundMessages.ReceivedCalls());
        Assert.Empty(this._media.ReceivedCalls());
    }

    [Fact]
    public async Task Process_Success_MarksProcessedAndNeverReleasesOrDeadLetters()
    {
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .Returns(new ApplyInboundResult(false, Guid.CreateVersion7(), 1, Guid.CreateVersion7(), InboundPlacement.Appended));
        InboundEventRecord inbound = Event(Payload(InboundEventPayload.CurrentVersion, "chat.text"), attempts: 1);

        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Replayed, outcome);
        await this._events.Received(1).MarkInboundEventProcessedAsync(this._organization, inbound.Id, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._events.DidNotReceiveWithAnyArgs().ReleaseInboundEventAsync(default, default, default!, default, default).ConfigureAwait(true);
        await this._events.DidNotReceiveWithAnyArgs().DeadLetterInboundEventAsync(default, default, default!, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_CancellationRequested_Propagates_AndDoesNotRelease()
    {
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new OperationCanceledException());
        InboundEventRecord inbound = Event(Payload(InboundEventPayload.CurrentVersion, "chat.text"), attempts: 1);

        _ = await Assert.ThrowsAsync<OperationCanceledException>(
            () => this.CreateProcessor().ProcessAsync(this._organization, inbound, CancellationToken.None)).ConfigureAwait(true);

        await this._events.DidNotReceiveWithAnyArgs().ReleaseInboundEventAsync(default, default, default!, default, default).ConfigureAwait(true);
        await this._events.DidNotReceiveWithAnyArgs().DeadLetterInboundEventAsync(default, default, default!, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_Created_RunsMarkProcessedThenRouteThenReadsThenPublishes_InOrder()
    {
        this.ArrangeCreated();
        InboundEventRecord inbound = Event(Payload(InboundEventPayload.CurrentVersion, "chat.text"), attempts: 1);

        InboundEventOutcome outcome = await this.CreateProcessorWithFanOut().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Created, outcome);
        Received.InOrder(() =>
        {
            _ = this._events.MarkInboundEventProcessedAsync(this._organization, inbound.Id, Arg.Any<CancellationToken>());
            _ = this._routing.RouteConversationAsync(this._organization, this._conversationId, Arg.Any<CancellationToken>());
            _ = this._messages.GetMessageBySeqAsync(this._organization, this._conversationId, 7, Arg.Any<CancellationToken>());
            _ = this._conversations.GetConversationSummaryAsync(this._organization, MemberId.Empty, this._conversationId, Arg.Any<CancellationToken>());
            _ = this._realtime.PublishMessageAndConversationAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<ConversationSummary>(), Arg.Any<CancellationToken>());
        });
        Assert.Empty(this._inbox.ReceivedCalls());
        await this.Contacts.DidNotReceiveWithAnyArgs().PublishChannelContactChangedAsync(default, default!, default!, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_Replayed_DoesNoFanOut()
    {
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .Returns(new ApplyInboundResult(false, this._conversationId, 7, Guid.CreateVersion7(), InboundPlacement.Appended, true));
        InboundEventRecord inbound = Event(Payload(InboundEventPayload.CurrentVersion, "chat.text"), attempts: 1);

        InboundEventOutcome outcome = await this.CreateProcessorWithFanOut().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Replayed, outcome);
        await this._events.Received(1).MarkInboundEventProcessedAsync(this._organization, inbound.Id, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Empty(this._routing.ReceivedCalls());
        Assert.Empty(this._messages.ReceivedCalls());
        Assert.Empty(this._conversations.ReceivedCalls());
        Assert.Empty(this._inbox.ReceivedCalls());
        Assert.Empty(this._realtime.ReceivedCalls());
    }

    [Fact]
    public async Task Process_FanOutCancellation_Propagates_AndTheEventStaysProcessed()
    {
        this.ArrangeCreated();
        _ = this._realtime
            .PublishMessageAndConversationAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<ConversationSummary>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new OperationCanceledException());
        InboundEventRecord inbound = Event(Payload(InboundEventPayload.CurrentVersion, "chat.text"), attempts: 1);

        _ = await Assert.ThrowsAsync<OperationCanceledException>(
            () => this.CreateProcessorWithFanOut().ProcessAsync(this._organization, inbound, CancellationToken.None)).ConfigureAwait(true);

        await this._events.Received(1).MarkInboundEventProcessedAsync(this._organization, inbound.Id, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this.AssertNeverReleasedOrDeadLetteredAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_MarkProcessedThrows_PropagatesAndNeverFansOut()
    {
        this.ArrangeCreated();
        _ = this._events
            .MarkInboundEventProcessedAsync(this._organization, Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TimeoutException());
        InboundEventRecord inbound = Event(Payload(InboundEventPayload.CurrentVersion, "chat.text"), attempts: 1);

        _ = await Assert.ThrowsAsync<TimeoutException>(
            () => this.CreateProcessorWithFanOut().ProcessAsync(this._organization, inbound, CancellationToken.None)).ConfigureAwait(true);

        Assert.Empty(this._routing.ReceivedCalls());
        Assert.Empty(this._messages.ReceivedCalls());
        Assert.Empty(this._realtime.ReceivedCalls());
        await this.AssertNeverReleasedOrDeadLetteredAsync().ConfigureAwait(true);
    }

    private async Task AssertNeverReleasedOrDeadLetteredAsync()
    {
        await this._events.DidNotReceiveWithAnyArgs().ReleaseInboundEventAsync(default, default, default!, default, default).ConfigureAwait(true);
        await this._events.DidNotReceiveWithAnyArgs().DeadLetterInboundEventAsync(default, default, default!, default).ConfigureAwait(true);
    }

    private void ArrangeCreated()
    {
        Guid messageId = Guid.CreateVersion7();
        ConversationRecord conversation = new()
        {
            OrganizationId = this._organization,
            Id = this._conversationId,
            ChannelAccountId = Guid.CreateVersion7(),
            ContactId = Guid.CreateVersion7(),
            ProviderThreadId = "thread-1",
            State = ConversationState.Open,
        };
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .Returns(new ApplyInboundResult(true, this._conversationId, 7, messageId, InboundPlacement.Appended));
        _ = this._messages
            .GetMessageBySeqAsync(this._organization, this._conversationId, 7, Arg.Any<CancellationToken>())
            .Returns(new ChannelMessageRecord
            {
                OrganizationId = this._organization,
                ConversationId = this._conversationId,
                Id = messageId,
                Direction = MessageDirection.Inbound,
                Body = SecretText,
            });
        _ = this._conversations
            .GetConversationSummaryAsync(this._organization, MemberId.Empty, this._conversationId, Arg.Any<CancellationToken>())
            .Returns(new ConversationSummary { Conversation = conversation, ContactDisplayName = ContactName, LastMessagePreview = SecretText });
    }

    private InboundEventProcessor CreateProcessorWithFanOut()
        => new(
            this._events,
            new InboundEventApplier(this._inboundMessages, this._media, TimeProvider.System, NullLogger.Instance),
            NullLogger.Instance,
            new InboundMessageFanOut(this._conversations, this._messages, this._realtime, this.Contacts, Substitute.For<IDealRealtimeNotifier>(), NullLogger.Instance, this._routing, this._inbox),
            InboundRetryPolicy.Default);

    private static string Payload(int version, string msgType)
        => JsonSerializer.Serialize(
            new InboundEventPayload(version, "thread-1", "m1", ContactName: "Khách Hàng", Text: SecretText, Placeholder: "[" + msgType + "]"),
            OmnichannelPayloadJsonContext.Default.InboundEventPayload);

    private static InboundEventRecord Event(string payloadJson, int attempts)
        => new()
        {
            OrganizationId = OrganizationId.NewVersion7(),
            Id = Guid.CreateVersion7(),
            ChannelAccountId = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            ProviderEventKey = "msg:m1",
            PayloadJson = payloadJson,
            Attempts = attempts,
        };

    private InboundEventProcessor CreateProcessor()
        => new(
            this._events,
            new InboundEventApplier(this._inboundMessages, this._media, TimeProvider.System, NullLogger.Instance),
            NullLogger.Instance,
            this._fanOut,
            InboundRetryPolicy.Default);
}
