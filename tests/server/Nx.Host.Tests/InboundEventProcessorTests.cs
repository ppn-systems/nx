// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Omnichannel.Inbound;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Domain.Omnichannel.Inbox;
using Nx.Host.Omnichannel;
using Nx.Host.Tests.Realtime;
using Nx.Infrastructure.Omnichannel;
using Nx.Server.TestDoubles;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>Classification of inbound event failures by <see cref="InboundEventProcessor"/> (no database).</summary>
public sealed class InboundEventProcessorTests
{
    private const string SecretText = "secret customer text";
    private const string ContactName = "Khách Hàng";
    private const string ContactPhone = "+84 900 000 123";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly IInboundEventStore _events = Substitute.For<IInboundEventStore>();
    private readonly IInboundMessageStore _inboundMessages = Substitute.For<IInboundMessageStore>();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly IMessageStateStore _states = Substitute.For<IMessageStateStore>();
    private readonly IConversationStore _conversations = Substitute.For<IConversationStore>();
    private readonly IMessageStore _messages = Substitute.For<IMessageStore>();
    private readonly IOmnichannelRealtimeNotifier _realtime = Substitute.For<IOmnichannelRealtimeNotifier>();
    private readonly IRoutingService _routing = Substitute.For<IRoutingService>();
    private readonly IInboxQueryStore _inbox = Substitute.For<IInboxQueryStore>();
    private readonly RecordingLogger _logger = new();
    private readonly Guid _conversationId = Guid.CreateVersion7();
    private ContactProfile? _contact;

    [Fact]
    public async Task Process_UnparseablePayload_DeadLettersImmediatelyWithTheParserCode()
    {
        InboundEventRecord inbound = Event(Payload(99, "chat.text"), attempts: 1);

        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.DeadLettered, outcome);
        await this._events.Received(1).DeadLetterInboundEventAsync(this._organization, inbound.Id, "unsupported_payload_version", Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._events.DidNotReceiveWithAnyArgs().ReleaseInboundEventAsync(default, default, default!, default, default).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(1, 30)]
    [InlineData(4, 240)]
    public async Task Process_TransientApplyFailure_ReleasesWithTheScheduledDelayAndTheExceptionTypeName(int attempts, int expectedSeconds)
    {
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(SecretText));
        InboundEventRecord inbound = Event(Payload(1, "chat.text"), attempts);

        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Failed, outcome);
        await this._events.Received(1).ReleaseInboundEventAsync(
            this._organization, inbound.Id, nameof(InvalidOperationException), TimeSpan.FromSeconds(expectedSeconds), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._events.DidNotReceiveWithAnyArgs().DeadLetterInboundEventAsync(default, default, default!, default).ConfigureAwait(true);
        Assert.DoesNotContain(
            this._events.ReceivedCalls().SelectMany(c => c.GetArguments()),
            a => a is string s && s.Contains(SecretText, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Process_TransientFailureOnTheLastAttempt_DeadLettersAsRetryExhaustedWithTheTypeName()
    {
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(SecretText));
        InboundEventRecord inbound = Event(Payload(1, "chat.text"), attempts: 50);

        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.DeadLettered, outcome);
        await this._events.Received(1).DeadLetterInboundEventAsync(this._organization, inbound.Id, "retry_exhausted:InvalidOperationException", Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._events.DidNotReceiveWithAnyArgs().ReleaseInboundEventAsync(default, default, default!, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_AttemptsAboveTheCeiling_DeadLettersWithoutTouchingTheStores()
    {
        InboundEventRecord inbound = Event(Payload(1, "chat.text"), attempts: 51);

        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.DeadLettered, outcome);
        await this._events.Received(1).DeadLetterInboundEventAsync(this._organization, inbound.Id, "retry_exhausted", Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Empty(this._inboundMessages.ReceivedCalls());
        Assert.Empty(this._media.ReceivedCalls());
        Assert.Empty(this._states.ReceivedCalls());
    }

    [Fact]
    public async Task Process_RecallActionThrowing_IsClassifiedTransient()
    {
        _ = this._states
            .MarkRecalledByProviderIdAsync(this._organization, Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TimeoutException(SecretText));
        InboundEventRecord inbound = Event(RecallPayload(), attempts: 2);

        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Failed, outcome);
        await this._events.Received(1).ReleaseInboundEventAsync(
            this._organization, inbound.Id, nameof(TimeoutException), TimeSpan.FromSeconds(60), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_Success_MarksProcessedAndNeverReleasesOrDeadLetters()
    {
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .Returns(new ApplyInboundResult(false, Guid.CreateVersion7(), 1, Guid.CreateVersion7(), InboundPlacement.Appended));
        InboundEventRecord inbound = Event(Payload(1, "chat.text"), attempts: 1);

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
        InboundEventRecord inbound = Event(Payload(1, "chat.text"), attempts: 1);

        _ = await Assert.ThrowsAsync<OperationCanceledException>(
            () => this.CreateProcessor().ProcessAsync(this._organization, inbound, CancellationToken.None)).ConfigureAwait(true);

        await this._events.DidNotReceiveWithAnyArgs().ReleaseInboundEventAsync(default, default, default!, default, default).ConfigureAwait(true);
        await this._events.DidNotReceiveWithAnyArgs().DeadLetterInboundEventAsync(default, default, default!, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_Created_RunsMarkProcessedThenRouteThenPublishMessageThenSummary_InOrder()
    {
        this.ArrangeCreated(contactChanged: false);
        InboundEventRecord inbound = Event(Payload(1, "chat.text"), attempts: 1);

        InboundEventOutcome outcome = await this.CreateProcessorWithFanOut().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Created, outcome);
        Received.InOrder(() =>
        {
            _ = this._events.MarkInboundEventProcessedAsync(this._organization, inbound.Id, Arg.Any<CancellationToken>());
            _ = this._routing.RouteConversationAsync(this._organization, this._conversationId, Arg.Any<CancellationToken>());
            _ = this._messages.GetMessageBySeqAsync(this._organization, this._conversationId, 7, Arg.Any<CancellationToken>());
            _ = this._realtime.PublishChannelMessageAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<CancellationToken>());
            _ = this._conversations.GetConversationSummaryAsync(this._organization, MemberId.Empty, this._conversationId, Arg.Any<CancellationToken>());
            _ = this._realtime.PublishConversationChangedAsync(this._organization, Arg.Any<ConversationSummary>(), Arg.Any<CancellationToken>());
        });
        Assert.Empty(this._inbox.ReceivedCalls());
        await this._realtime.DidNotReceiveWithAnyArgs().PublishChannelContactChangedAsync(default, default!, default!, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_CreatedWithContactChanged_PublishesTheContactLast()
    {
        this.ArrangeCreated(contactChanged: true);
        InboundEventRecord inbound = Event(Payload(1, "chat.text"), attempts: 1);

        InboundEventOutcome outcome = await this.CreateProcessorWithFanOut().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Created, outcome);
        ContactProfile contact = this._contact!;
        Received.InOrder(() =>
        {
            _ = this._events.MarkInboundEventProcessedAsync(this._organization, inbound.Id, Arg.Any<CancellationToken>());
            _ = this._routing.RouteConversationAsync(this._organization, this._conversationId, Arg.Any<CancellationToken>());
            _ = this._messages.GetMessageBySeqAsync(this._organization, this._conversationId, 7, Arg.Any<CancellationToken>());
            _ = this._realtime.PublishChannelMessageAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<CancellationToken>());
            _ = this._conversations.GetConversationSummaryAsync(this._organization, MemberId.Empty, this._conversationId, Arg.Any<CancellationToken>());
            _ = this._realtime.PublishConversationChangedAsync(this._organization, Arg.Any<ConversationSummary>(), Arg.Any<CancellationToken>());
            _ = this._conversations.GetConversationAsync(this._organization, this._conversationId, Arg.Any<CancellationToken>());
            _ = this._inbox.GetContactAsync(this._organization, Arg.Any<Guid>(), Arg.Any<CancellationToken>());
            _ = this._inbox.GetRowsAsync(this._organization, MemberId.Empty, contact.ConversationIds, Arg.Any<CancellationToken>());
            _ = this._realtime.PublishChannelContactChangedAsync(this._organization, contact, Arg.Any<IReadOnlyList<ConversationSummary>>(), Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task Process_Replayed_DoesNoFanOut()
    {
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .Returns(new ApplyInboundResult(false, this._conversationId, 7, Guid.CreateVersion7(), InboundPlacement.Appended, true));
        InboundEventRecord inbound = Event(Payload(1, "chat.text"), attempts: 1);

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
    public async Task Process_RoutingThrows_StillPublishesAndReturnsCreated_AndNeverReleases()
    {
        this.ArrangeCreated(contactChanged: false);
        _ = this._routing
            .RouteConversationAsync(this._organization, this._conversationId, Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(SecretText));
        InboundEventRecord inbound = Event(Payload(1, "chat.text"), attempts: 1);

        InboundEventOutcome outcome = await this.CreateProcessorWithFanOut().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Created, outcome);
        await this._realtime.Received(1).PublishChannelMessageAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._realtime.Received(1).PublishConversationChangedAsync(this._organization, Arg.Any<ConversationSummary>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this.AssertNeverReleasedOrDeadLetteredAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_MessagePublishThrows_SkipsTheSummaryButStillPublishesTheContact_AndReturnsCreated()
    {
        this.ArrangeCreated(contactChanged: true);
        _ = this._realtime
            .PublishChannelMessageAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(SecretText));
        InboundEventRecord inbound = Event(Payload(1, "chat.text"), attempts: 1);

        InboundEventOutcome outcome = await this.CreateProcessorWithFanOut().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Created, outcome);
        await this._realtime.DidNotReceiveWithAnyArgs().PublishConversationChangedAsync(default, default!, default).ConfigureAwait(true);
        await this._realtime.Received(1).PublishChannelContactChangedAsync(this._organization, Arg.Any<ContactProfile>(), Arg.Any<IReadOnlyList<ConversationSummary>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this.AssertNeverReleasedOrDeadLetteredAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_ContactPublishThrows_ReturnsCreated_AndEverythingElseWasPublished()
    {
        this.ArrangeCreated(contactChanged: true);
        _ = this._realtime
            .PublishChannelContactChangedAsync(this._organization, Arg.Any<ContactProfile>(), Arg.Any<IReadOnlyList<ConversationSummary>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(SecretText));
        InboundEventRecord inbound = Event(Payload(1, "chat.text"), attempts: 1);

        InboundEventOutcome outcome = await this.CreateProcessorWithFanOut().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Created, outcome);
        _ = await this._routing.Received(1).RouteConversationAsync(this._organization, this._conversationId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._realtime.Received(1).PublishChannelMessageAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._realtime.Received(1).PublishConversationChangedAsync(this._organization, Arg.Any<ConversationSummary>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this.AssertNeverReleasedOrDeadLetteredAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_FanOutCancellation_Propagates_AndTheEventStaysProcessed()
    {
        this.ArrangeCreated(contactChanged: false);
        _ = this._realtime
            .PublishChannelMessageAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new OperationCanceledException());
        InboundEventRecord inbound = Event(Payload(1, "chat.text"), attempts: 1);

        _ = await Assert.ThrowsAsync<OperationCanceledException>(
            () => this.CreateProcessorWithFanOut().ProcessAsync(this._organization, inbound, CancellationToken.None)).ConfigureAwait(true);

        await this._events.Received(1).MarkInboundEventProcessedAsync(this._organization, inbound.Id, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this.AssertNeverReleasedOrDeadLetteredAsync().ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_MarkProcessedThrows_PropagatesAndNeverFansOut()
    {
        this.ArrangeCreated(contactChanged: true);
        _ = this._events
            .MarkInboundEventProcessedAsync(this._organization, Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TimeoutException());
        InboundEventRecord inbound = Event(Payload(1, "chat.text"), attempts: 1);

        _ = await Assert.ThrowsAsync<TimeoutException>(
            () => this.CreateProcessorWithFanOut().ProcessAsync(this._organization, inbound, CancellationToken.None)).ConfigureAwait(true);

        Assert.Empty(this._routing.ReceivedCalls());
        Assert.Empty(this._messages.ReceivedCalls());
        Assert.Empty(this._realtime.ReceivedCalls());
        await this.AssertNeverReleasedOrDeadLetteredAsync().ConfigureAwait(true);
    }

    [Theory]
    [InlineData("route")]
    [InlineData("publish")]
    [InlineData("contact")]
    public async Task Process_FanOutFailures_LogWarningsWithoutMessageTextNamesOrPhones(string stage)
    {
        this.ArrangeCreated(contactChanged: true);
        InvalidOperationException boom = new("boom");
        _ = stage switch
        {
            "route" => this._routing.RouteConversationAsync(this._organization, this._conversationId, Arg.Any<CancellationToken>()).ThrowsAsync(boom),
            "publish" => this._realtime.PublishChannelMessageAsync(this._organization, Arg.Any<ChannelMessageRecord>(), Arg.Any<CancellationToken>()).ThrowsAsync(boom),
            _ => this._realtime.PublishChannelContactChangedAsync(this._organization, Arg.Any<ContactProfile>(), Arg.Any<IReadOnlyList<ConversationSummary>>(), Arg.Any<CancellationToken>()).ThrowsAsync(boom),
        };

        InboundEventRecord inbound = Event(Payload(1, "chat.text"), attempts: 1);

        _ = await this.CreateProcessorWithFanOut().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        LogEntry entry = Assert.Single(this._logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.DoesNotContain(SecretText, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(ContactName, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(ContactPhone, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("900 000 123", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("900000123", LogPrivacy.StripIdentifiers(entry.Message).Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.False(LogPrivacy.ContainsDigitRun(entry.Message, 9), "Log message holds a phone-like digit run: " + LogPrivacy.StripIdentifiers(entry.Message));
        Assert.DoesNotContain(
            this._events.ReceivedCalls().SelectMany(c => c.GetArguments()),
            a => a is string s && s.Contains(SecretText, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Process_FanOut_EveryPortCallCarriesTheCallersOrganization()
    {
        this.ArrangeCreated(contactChanged: true);
        InboundEventRecord inbound = Event(Payload(1, "chat.text"), attempts: 1);

        _ = await this.CreateProcessorWithFanOut().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        object[] substitutes = [this._routing, this._messages, this._conversations, this._inbox, this._realtime];
        int calls = 0;
        foreach (object substitute in substitutes)
        {
            foreach (NSubstitute.Core.ICall call in substitute.ReceivedCalls())
            {
                calls++;
                Assert.Equal(this._organization, call.GetArguments()[0]);
            }
        }

        Assert.True(calls >= 9, $"expected the full fan-out to run, saw {calls} port calls.");
    }

    private async Task AssertNeverReleasedOrDeadLetteredAsync()
    {
        await this._events.DidNotReceiveWithAnyArgs().ReleaseInboundEventAsync(default, default, default!, default, default).ConfigureAwait(true);
        await this._events.DidNotReceiveWithAnyArgs().DeadLetterInboundEventAsync(default, default, default!, default).ConfigureAwait(true);
    }

    private void ArrangeCreated(bool contactChanged)
    {
        Guid messageId = Guid.CreateVersion7();
        Guid contactId = Guid.CreateVersion7();
        ConversationRecord conversation = new()
        {
            OrganizationId = this._organization,
            Id = this._conversationId,
            ChannelAccountId = Guid.CreateVersion7(),
            ContactId = contactId,
            ProviderThreadId = "thread-1",
            State = ConversationState.Open,
        };
        this._contact = new ContactProfile { Id = contactId, DisplayName = ContactName, Phone = ContactPhone, ConversationIds = [this._conversationId] };
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .Returns(new ApplyInboundResult(true, this._conversationId, 7, messageId, InboundPlacement.Appended, contactChanged));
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
        _ = this._conversations
            .GetConversationAsync(this._organization, this._conversationId, Arg.Any<CancellationToken>())
            .Returns(conversation);
        _ = this._inbox
            .GetContactAsync(this._organization, contactId, Arg.Any<CancellationToken>())
            .Returns(this._contact);
        _ = this._inbox
            .GetRowsAsync(this._organization, MemberId.Empty, Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([new ConversationSummary { Conversation = conversation }]);
    }

    private InboundEventProcessor CreateProcessorWithFanOut()
        => new(
            this._events,
            InboundChannelHandlerRegistry.CreateDefault(this._inboundMessages, this._media, this._states, TimeProvider.System, this._logger),
            this._logger,
            new InboundMessageFanOut(this._conversations, this._messages, this._realtime, this._logger, this._routing, this._inbox));

    private static string Payload(int version, string msgType)
        => JsonSerializer.Serialize(
            new ZaloInboundPayload(version, "thread-1", "uid-1", "Khách Hàng", "m1", "c1", msgType, 1_800_000_000_000, false, SecretText, []),
            OmnichannelPayloadJsonContext.Default.ZaloInboundPayload);

    private static string RecallPayload()
        => JsonSerializer.Serialize(
            new ZaloInboundPayload(3, "thread-1", "uid-1", "Khách Hàng", "m2", "c2", "chat.text", 1_800_000_000_000, false, null, [], ZaloInboundPayload.KindRecall, "m1"),
            OmnichannelPayloadJsonContext.Default.ZaloInboundPayload);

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
            InboundChannelHandlerRegistry.CreateDefault(this._inboundMessages, this._media, this._states, TimeProvider.System, NullLogger.Instance),
            NullLogger.Instance,
            new InboundMessageFanOut(this._conversations, this._messages, this._realtime, NullLogger.Instance));
}

/// <summary>The processor's ingest half in isolation: it only hands a created message to <see cref="IInboundMessageFanOut"/> (no database).</summary>
public sealed class InboundEventProcessorIngestTests
{
    private const string SecretText = "secret customer text";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly IInboundEventStore _events = Substitute.For<IInboundEventStore>();
    private readonly IInboundMessageStore _inboundMessages = Substitute.For<IInboundMessageStore>();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly IMessageStateStore _states = Substitute.For<IMessageStateStore>();
    private readonly IInboundMessageFanOut _fanOut = Substitute.For<IInboundMessageFanOut>();

    [Fact]
    public async Task Process_Created_CallsTheFanOutOnceAfterMarkProcessed()
    {
        ApplyInboundResult applied = new(true, Guid.CreateVersion7(), 7, Guid.CreateVersion7(), InboundPlacement.Appended, true);
        _ = this._inboundMessages.ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>()).Returns(applied);
        InboundEventRecord inbound = Event(Payload("chat.text"));

        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Created, outcome);
        Received.InOrder(() =>
        {
            _ = this._events.MarkInboundEventProcessedAsync(this._organization, inbound.Id, Arg.Any<CancellationToken>());
            _ = this._fanOut.PublishCommittedAsync(this._organization, applied, Arg.Any<CancellationToken>());
        });
        await this._fanOut.Received(1).PublishCommittedAsync(this._organization, applied, Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_Replayed_NeverCallsTheFanOut()
    {
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .Returns(new ApplyInboundResult(false, Guid.CreateVersion7(), 7, Guid.CreateVersion7(), InboundPlacement.Appended));

        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._organization, Event(Payload("chat.text")), CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Replayed, outcome);
        Assert.Empty(this._fanOut.ReceivedCalls());
    }

    [Fact]
    public async Task Process_TransientFailure_NeverCallsTheFanOut()
    {
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(SecretText));

        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._organization, Event(Payload("chat.text")), CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Failed, outcome);
        Assert.Empty(this._fanOut.ReceivedCalls());
    }

    [Fact]
    public async Task Process_DeadLetter_NeverCallsTheFanOut()
    {
        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._organization, Event("{}"), CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.DeadLettered, outcome);
        Assert.Empty(this._fanOut.ReceivedCalls());
    }

    [Fact]
    public async Task Process_RecallAction_NeverCallsTheFanOut()
    {
        _ = this._states
            .MarkRecalledByProviderIdAsync(this._organization, Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(true);
        string recall = JsonSerializer.Serialize(
            new ZaloInboundPayload(3, "thread-1", "uid-1", "Khách Hàng", "m2", "c2", "chat.text", 1_800_000_000_000, false, null, [], ZaloInboundPayload.KindRecall, "m1"),
            OmnichannelPayloadJsonContext.Default.ZaloInboundPayload);

        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._organization, Event(recall), CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Created, outcome);
        Assert.Empty(this._fanOut.ReceivedCalls());
    }

    [Fact]
    public async Task Process_FanOutThrowsOperationCanceled_Propagates_AndTheEventStaysProcessed()
    {
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .Returns(new ApplyInboundResult(true, Guid.CreateVersion7(), 7, Guid.CreateVersion7(), InboundPlacement.Appended));
        _ = this._fanOut
            .PublishCommittedAsync(this._organization, Arg.Any<ApplyInboundResult>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new OperationCanceledException());
        InboundEventRecord inbound = Event(Payload("chat.text"));

        _ = await Assert.ThrowsAsync<OperationCanceledException>(
            () => this.CreateProcessor().ProcessAsync(this._organization, inbound, CancellationToken.None)).ConfigureAwait(true);

        await this._events.Received(1).MarkInboundEventProcessedAsync(this._organization, inbound.Id, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._events.DidNotReceiveWithAnyArgs().ReleaseInboundEventAsync(default, default, default!, default, default).ConfigureAwait(true);
        await this._events.DidNotReceiveWithAnyArgs().DeadLetterInboundEventAsync(default, default, default!, default).ConfigureAwait(true);
    }

    private static string Payload(string msgType)
        => JsonSerializer.Serialize(
            new ZaloInboundPayload(1, "thread-1", "uid-1", "Khách Hàng", "m1", "c1", msgType, 1_800_000_000_000, false, SecretText, []),
            OmnichannelPayloadJsonContext.Default.ZaloInboundPayload);

    private static InboundEventRecord Event(string payloadJson)
        => new()
        {
            OrganizationId = OrganizationId.NewVersion7(),
            Id = Guid.CreateVersion7(),
            ChannelAccountId = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.ZaloPersonal,
            ProviderEventKey = "msg:m1",
            PayloadJson = payloadJson,
            Attempts = 1,
        };

    private InboundEventProcessor CreateProcessor()
        => new(this._events, InboundChannelHandlerRegistry.CreateDefault(this._inboundMessages, this._media, this._states, TimeProvider.System, NullLogger.Instance), NullLogger.Instance, this._fanOut);
}
