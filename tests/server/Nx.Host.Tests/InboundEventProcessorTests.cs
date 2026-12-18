// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Omnichannel;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>Classification of inbound event failures by <see cref="InboundEventProcessor"/> (no database).</summary>
public sealed class InboundEventProcessorTests
{
    private const string SecretText = "secret customer text";

    private readonly OrganizationId _org = OrganizationId.NewVersion7();
    private readonly IInboundEventStore _events = Substitute.For<IInboundEventStore>();
    private readonly IInboundMessageStore _inboundMessages = Substitute.For<IInboundMessageStore>();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly IMessageStateStore _states = Substitute.For<IMessageStateStore>();
    private readonly IConversationStore _conversations = Substitute.For<IConversationStore>();
    private readonly IMessageStore _messages = Substitute.For<IMessageStore>();
    private readonly IOmnichannelRealtimeNotifier _realtime = Substitute.For<IOmnichannelRealtimeNotifier>();

    [Fact]
    public async Task Process_UnparseablePayload_DeadLettersImmediatelyWithTheParserCode()
    {
        InboundEventRecord inbound = Event(Payload(99, "chat.text"), attempts: 1);

        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._org, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.DeadLettered, outcome);
        await this._events.Received(1).DeadLetterInboundEventAsync(this._org, inbound.Id, "unsupported_payload_version", Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._events.DidNotReceiveWithAnyArgs().ReleaseInboundEventAsync(default, default, default!, default, default).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(1, 30)]
    [InlineData(4, 240)]
    public async Task Process_TransientApplyFailure_ReleasesWithTheScheduledDelayAndTheExceptionTypeName(int attempts, int expectedSeconds)
    {
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._org, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(SecretText));
        InboundEventRecord inbound = Event(Payload(1, "chat.text"), attempts);

        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._org, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Failed, outcome);
        await this._events.Received(1).ReleaseInboundEventAsync(
            this._org, inbound.Id, nameof(InvalidOperationException), TimeSpan.FromSeconds(expectedSeconds), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._events.DidNotReceiveWithAnyArgs().DeadLetterInboundEventAsync(default, default, default!, default).ConfigureAwait(true);
        Assert.DoesNotContain(
            this._events.ReceivedCalls().SelectMany(c => c.GetArguments()),
            a => a is string s && s.Contains(SecretText, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Process_TransientFailureOnTheLastAttempt_DeadLettersAsRetryExhaustedWithTheTypeName()
    {
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._org, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(SecretText));
        InboundEventRecord inbound = Event(Payload(1, "chat.text"), attempts: 50);

        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._org, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.DeadLettered, outcome);
        await this._events.Received(1).DeadLetterInboundEventAsync(this._org, inbound.Id, "retry_exhausted:InvalidOperationException", Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._events.DidNotReceiveWithAnyArgs().ReleaseInboundEventAsync(default, default, default!, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_AttemptsAboveTheCeiling_DeadLettersWithoutTouchingTheStores()
    {
        InboundEventRecord inbound = Event(Payload(1, "chat.text"), attempts: 51);

        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._org, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.DeadLettered, outcome);
        await this._events.Received(1).DeadLetterInboundEventAsync(this._org, inbound.Id, "retry_exhausted", Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Empty(this._inboundMessages.ReceivedCalls());
        Assert.Empty(this._media.ReceivedCalls());
        Assert.Empty(this._states.ReceivedCalls());
    }

    [Fact]
    public async Task Process_RecallActionThrowing_IsClassifiedTransient()
    {
        _ = this._states
            .MarkRecalledByProviderIdAsync(this._org, Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TimeoutException(SecretText));
        InboundEventRecord inbound = Event(RecallPayload(), attempts: 2);

        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._org, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Failed, outcome);
        await this._events.Received(1).ReleaseInboundEventAsync(
            this._org, inbound.Id, nameof(TimeoutException), TimeSpan.FromSeconds(60), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_Success_MarksProcessedAndNeverReleasesOrDeadLetters()
    {
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._org, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .Returns(new ApplyInboundResult(false, Guid.CreateVersion7(), 1, Guid.CreateVersion7()));
        InboundEventRecord inbound = Event(Payload(1, "chat.text"), attempts: 1);

        InboundEventOutcome outcome = await this.CreateProcessor().ProcessAsync(this._org, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Replayed, outcome);
        await this._events.Received(1).MarkInboundEventProcessedAsync(this._org, inbound.Id, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._events.DidNotReceiveWithAnyArgs().ReleaseInboundEventAsync(default, default, default!, default, default).ConfigureAwait(true);
        await this._events.DidNotReceiveWithAnyArgs().DeadLetterInboundEventAsync(default, default, default!, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_CancellationRequested_Propagates_AndDoesNotRelease()
    {
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._org, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new OperationCanceledException());
        InboundEventRecord inbound = Event(Payload(1, "chat.text"), attempts: 1);

        _ = await Assert.ThrowsAsync<OperationCanceledException>(
            () => this.CreateProcessor().ProcessAsync(this._org, inbound, CancellationToken.None)).ConfigureAwait(true);

        await this._events.DidNotReceiveWithAnyArgs().ReleaseInboundEventAsync(default, default, default!, default, default).ConfigureAwait(true);
        await this._events.DidNotReceiveWithAnyArgs().DeadLetterInboundEventAsync(default, default, default!, default).ConfigureAwait(true);
    }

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
            ProviderEventKey = "msg:m1",
            PayloadJson = payloadJson,
            ReceivedAt = DateTimeOffset.UnixEpoch,
            Attempts = attempts,
        };

    private InboundEventProcessor CreateProcessor()
        => new(this._events, this._inboundMessages, this._media, this._conversations, this._messages, this._states, this._realtime, TimeProvider.System, NullLogger.Instance);
}
