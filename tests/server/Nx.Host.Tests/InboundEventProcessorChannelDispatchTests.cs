// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Host.Omnichannel;
using Nx.Host.Tests.Realtime;
using Nx.Infrastructure.Omnichannel;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>Dispatch of claimed events by channel kind in <see cref="InboundEventProcessor"/> (no database).</summary>
public sealed class InboundEventProcessorChannelDispatchTests
{
    private const string Text = "secret customer text";
    private const string Psid = "psid-7781";
    private const string Mid = "mid-9913";
    private const string Url = "https://cdn.example.com/token-4455/a.jpg";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly IInboundEventStore _events = Substitute.For<IInboundEventStore>();
    private readonly IInboundMessageStore _inboundMessages = Substitute.For<IInboundMessageStore>();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly IMessageStateStore _states = Substitute.For<IMessageStateStore>();
    private readonly IInboundMessageFanOut _fanOut = Substitute.For<IInboundMessageFanOut>();
    private readonly RecordingLogger _logger = new();

    [Fact]
    public async Task Process_ZaloKindRecordWithDefaultKind_ParsesAsZalo()
    {
        InboundEventRecord inbound = Record(ZaloPayload(), null);
        Assert.Equal(ChannelKind.ZaloPersonal, inbound.ChannelKind);
        _ = this._inboundMessages.ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>()).Returns(Applied(true));

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Created, outcome);
        _ = await this._inboundMessages.Received(1).ApplyInboundMessageAsync(
            this._organization, Arg.Is<InboundMessageInput>(i => i.ProviderThreadId == "thread-1" && i.ProviderMessageId == "m1"), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_MessengerKind_AppliesInboundWithPsidAsThreadAndMidAsMessageId()
    {
        ApplyInboundResult applied = Applied(true);
        _ = this._inboundMessages.ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>()).Returns(applied);
        InboundEventRecord inbound = Record(MessengerPayload(), ChannelKind.FacebookPage);

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Created, outcome);
        _ = await this._inboundMessages.Received(1).ApplyInboundMessageAsync(
            this._organization,
            Arg.Is<InboundMessageInput>(i =>
                i.ChannelAccountId == inbound.ChannelAccountId
                && i.ProviderThreadId == Psid
                && i.ProviderUserId == Psid
                && i.ProviderMessageId == Mid
                && i.Body == Text
                && !i.IsSelf
                && i.AttachmentObjectId == null),
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._events.Received(1).MarkInboundEventProcessedAsync(this._organization, inbound.Id, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._fanOut.Received(1).PublishCommittedAsync(this._organization, applied, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Empty(this._media.ReceivedCalls());
    }

    [Fact]
    public async Task Process_MessengerKindReplay_DoesNotFanOut()
    {
        _ = this._inboundMessages.ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>()).Returns(Applied(false));

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, Record(MessengerPayload(), ChannelKind.FacebookPage), CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Replayed, outcome);
        Assert.Empty(this._fanOut.ReceivedCalls());
    }

    [Fact]
    public async Task Process_UnknownKind_DeadLettersWithUnsupportedChannelKind()
    {
        InboundEventRecord inbound = Record(MessengerPayload(), (ChannelKind)99);

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.DeadLettered, outcome);
        await this._events.Received(1).DeadLetterInboundEventAsync(this._organization, inbound.Id, "unsupported_channel_kind", Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Empty(this._inboundMessages.ReceivedCalls());
        await this._events.DidNotReceiveWithAnyArgs().MarkInboundEventProcessedAsync(default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_MessengerKindWithZaloShapedPayload_DeadLettersInvalidPayload()
    {
        InboundEventRecord inbound = Record(ZaloPayload(), ChannelKind.FacebookPage);

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.DeadLettered, outcome);
        await this._events.Received(1).DeadLetterInboundEventAsync(this._organization, inbound.Id, "invalid_payload", Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Empty(this._inboundMessages.ReceivedCalls());
    }

    [Fact]
    public async Task Process_ZaloKindWithMessengerShapedPayload_DeadLettersInvalidPayload()
    {
        InboundEventRecord inbound = Record(MessengerPayload(), ChannelKind.ZaloPersonal);

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.DeadLettered, outcome);
        await this._events.Received(1).DeadLetterInboundEventAsync(this._organization, inbound.Id, "invalid_payload", Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Empty(this._inboundMessages.ReceivedCalls());
    }

    [Fact]
    public async Task Process_MessengerKindUnsupportedVersion_DeadLettersWithParserCode()
    {
        string json = JsonSerializer.Serialize(Payload() with { V = 3 }, OmnichannelPayloadJsonContext.Default.MessengerInboundPayload);
        InboundEventRecord inbound = Record(json, ChannelKind.FacebookPage);

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.DeadLettered, outcome);
        await this._events.Received(1).DeadLetterInboundEventAsync(this._organization, inbound.Id, "unsupported_payload_version", Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_MessengerKindTransientApplyFailure_ReleasesWithTypeNameOnly()
    {
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(Text + Psid + Mid + Url));
        InboundEventRecord inbound = Record(MessengerPayload(), ChannelKind.FacebookPage, attempts: 1);

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Failed, outcome);
        await this._events.Received(1).ReleaseInboundEventAsync(
            this._organization, inbound.Id, nameof(InvalidOperationException), TimeSpan.FromSeconds(30), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        string[] secrets = [Text, Psid, Mid, Url];
        IEnumerable<string> sent = this._events.ReceivedCalls().SelectMany(c => c.GetArguments()).OfType<string>();
        foreach (string secret in secrets)
        {
            Assert.DoesNotContain(sent, s => s.Contains(secret, StringComparison.Ordinal));
            Assert.DoesNotContain(this._logger.Entries, e => e.Message.Contains(secret, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Process_MessengerKindOnLastAttempt_DeadLettersRetryExhausted()
    {
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(Text));
        InboundEventRecord inbound = Record(MessengerPayload(), ChannelKind.FacebookPage, attempts: 50);

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.DeadLettered, outcome);
        await this._events.Received(1).DeadLetterInboundEventAsync(this._organization, inbound.Id, "retry_exhausted:InvalidOperationException", Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_MessengerDisabledAccount_DropsWithoutApplyDeadLetterOrRetry()
    {
        InboundEventRecord inbound = Record(MessengerPayload(), ChannelKind.FacebookPage) with { AccountState = ChannelAccountState.Disabled };

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Dropped, outcome);
        await this._events.Received(1).MarkInboundEventProcessedAsync(this._organization, inbound.Id, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Empty(this._inboundMessages.ReceivedCalls());
        Assert.Empty(this._fanOut.ReceivedCalls());
        await this._events.DidNotReceive().DeadLetterInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._events.DidNotReceive().ReleaseInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_MessengerDisabledAccountMalformedPayload_DropsInsteadOfDeadLettering()
    {
        InboundEventRecord inbound = Record("{not json", ChannelKind.FacebookPage) with { AccountState = ChannelAccountState.Disabled };

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Dropped, outcome);
        await this._events.DidNotReceive().DeadLetterInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_MessengerDisabledAccount_LogsOnlyEventIdAndChannelAccountId()
    {
        InboundEventRecord inbound = Record(MessengerPayload(), ChannelKind.FacebookPage) with { AccountState = ChannelAccountState.Disabled };

        _ = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        LogEntry entry = Assert.Single(this._logger.Entries);
        Assert.Contains(inbound.Id.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.Contains(inbound.ChannelAccountId.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Psid, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Mid, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Text, entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Process_MessengerNeedsReloginAccount_StillApplies()
    {
        _ = this._inboundMessages.ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>()).Returns(Applied(true));
        InboundEventRecord inbound = Record(MessengerPayload(), ChannelKind.FacebookPage) with { AccountState = ChannelAccountState.NeedsRelogin };

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Created, outcome);
    }

    private static ApplyInboundResult Applied(bool created) => new(created, Guid.CreateVersion7(), 3, Guid.CreateVersion7());

    private static MessengerInboundPayload Payload()
        => new(
            MessengerInboundPayload.Version1,
            "page-1",
            Psid,
            Mid,
            1_800_000_000_000,
            MessengerInboundPayload.KindMessage,
            Text,
            [new MessengerInboundAttachment("image", Url)]);

    private static string MessengerPayload() => JsonSerializer.Serialize(Payload(), OmnichannelPayloadJsonContext.Default.MessengerInboundPayload);

    private static string ZaloPayload()
        => JsonSerializer.Serialize(
            new ZaloInboundPayload(1, "thread-1", "uid-1", "Khach", "m1", "c1", "chat.text", 1_800_000_000_000, false, Text, []),
            OmnichannelPayloadJsonContext.Default.ZaloInboundPayload);

    private static InboundEventRecord Record(string json, ChannelKind? kind, int attempts = 0)
    {
        InboundEventRecord record = new()
        {
            OrganizationId = OrganizationId.NewVersion7(),
            Id = Guid.CreateVersion7(),
            ChannelAccountId = Guid.CreateVersion7(),
            ProviderEventKey = "msg:x",
            PayloadJson = json,
            Attempts = attempts,
        };
        return kind is { } k ? record with { ChannelKind = k } : record;
    }

    private InboundEventProcessor Processor()
        => new(this._events, InboundChannelHandlerRegistry.CreateDefault(this._inboundMessages, this._media, this._states, TimeProvider.System, this._logger), this._logger, this._fanOut);
}
