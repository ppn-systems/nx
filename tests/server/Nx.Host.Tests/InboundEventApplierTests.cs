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
using Nx.Domain.Storage;
using Nx.Host.Omnichannel;
using Nx.Host.Tests.Realtime;
using Nx.Infrastructure.Omnichannel;
using Xunit;

namespace Nx.Host.Tests;

/// <summary><see cref="InboundEventApplier"/> behind the processor: capability-driven rules of every platform (no database).</summary>
public sealed class InboundEventApplierTests
{
    private const string Text = "secret customer text";
    private const string ThreadId = "thread-7781";
    private const string Mid = "mid-9913";
    private const string Url = "https://cdn.example.com/token-4455/a.jpg";

    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly IInboundEventStore _events = Substitute.For<IInboundEventStore>();
    private readonly IInboundMessageStore _inboundMessages = Substitute.For<IInboundMessageStore>();
    private readonly IMediaObjectStore _media = Substitute.For<IMediaObjectStore>();
    private readonly IInboundMessageFanOut _fanOut = Substitute.For<IInboundMessageFanOut>();
    private readonly RecordingLogger _logger = new();

    [Theory]
    [InlineData(ChannelKind.ZaloPersonal)]
    [InlineData(ChannelKind.FacebookPage)]
    public async Task Process_EveryPlatform_AppliesTheSamePayloadAndFansOut(ChannelKind kind)
    {
        ApplyInboundResult applied = Applied(true);
        _ = this._inboundMessages.ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>()).Returns(applied);
        InboundEventRecord inbound = Record(PayloadJson(), kind);

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Created, outcome);
        _ = await this._inboundMessages.Received(1).ApplyInboundMessageAsync(
            this._organization,
            Arg.Is<InboundMessageInput>(i =>
                i.ChannelAccountId == inbound.ChannelAccountId
                && i.ProviderThreadId == ThreadId
                && i.ProviderUserId == ThreadId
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
    public async Task Process_MediaOfAnotherOrganization_IsIgnored()
    {
        OrganizationId other = OrganizationId.NewVersion7();
        StorageObjectRecord foreign = InboundMessageMapperTests.Media(other);
        _ = this._media.GetMediaObjectAsync(other, foreign.Id.Value, Arg.Any<CancellationToken>()).Returns(foreign);
        _ = this._inboundMessages.ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>()).Returns(Applied(true));
        string json = Serialize(Payload() with { Text = null, Attachments = [new InboundEventAttachment("image", ObjectId: foreign.Id.Value)] });

        _ = await this.Processor().ProcessAsync(this._organization, Record(json, ChannelKind.FacebookPage), CancellationToken.None).ConfigureAwait(true);

        _ = await this._media.Received(1).GetMediaObjectAsync(this._organization, foreign.Id.Value, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await this._inboundMessages.Received(1).ApplyInboundMessageAsync(
            this._organization, Arg.Is<InboundMessageInput>(i => i.AttachmentObjectId == null && i.Body == "[image]"), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_DisabledQrLoginAccount_StillApplies()
    {
        _ = this._inboundMessages.ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>()).Returns(Applied(true));
        InboundEventRecord inbound = Record(PayloadJson(), ChannelKind.ZaloPersonal) with { AccountState = ChannelAccountState.Disabled };

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Created, outcome);
    }

    [Fact]
    public async Task Process_SourceUrlStillPresent_LogsOnlyTheEventId_AndApplies()
    {
        _ = this._inboundMessages.ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>()).Returns(Applied(true));
        string json = Serialize(Payload() with { Text = null, Attachments = [new InboundEventAttachment("image", SourceUrl: Url)] });
        InboundEventRecord inbound = Record(json, ChannelKind.FacebookPage);

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Created, outcome);
        LogEntry entry = Assert.Single(this._logger.Entries);
        Assert.Contains(inbound.Id.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Url, entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Process_TokenAccountReplay_DoesNotFanOut()
    {
        _ = this._inboundMessages.ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>()).Returns(Applied(false));

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, Record(PayloadJson(), ChannelKind.FacebookPage), CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Replayed, outcome);
        Assert.Empty(this._fanOut.ReceivedCalls());
    }

    [Fact]
    public async Task Process_UnknownKind_DeadLettersWithUnsupportedChannelKind()
    {
        InboundEventRecord inbound = Record(PayloadJson(), (ChannelKind)99);

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.DeadLettered, outcome);
        await this._events.Received(1).DeadLetterInboundEventAsync(this._organization, inbound.Id, "unsupported_channel_kind", Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Empty(this._inboundMessages.ReceivedCalls());
        await this._events.DidNotReceiveWithAnyArgs().MarkInboundEventProcessedAsync(default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_TokenAccountTransientApplyFailure_ReleasesWithTypeNameOnly()
    {
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(Text + ThreadId + Mid + Url));
        InboundEventRecord inbound = Record(PayloadJson(), ChannelKind.FacebookPage, attempts: 1);

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Failed, outcome);
        await this._events.Received(1).ReleaseInboundEventAsync(
            this._organization, inbound.Id, nameof(InvalidOperationException), TimeSpan.FromSeconds(30), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        string[] secrets = [Text, ThreadId, Mid, Url];
        IEnumerable<string> sent = this._events.ReceivedCalls().SelectMany(c => c.GetArguments()).OfType<string>();
        foreach (string secret in secrets)
        {
            Assert.DoesNotContain(sent, s => s.Contains(secret, StringComparison.Ordinal));
            Assert.DoesNotContain(this._logger.Entries, e => e.Message.Contains(secret, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Process_TokenAccountOnLastAttempt_DeadLettersRetryExhausted()
    {
        _ = this._inboundMessages
            .ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(Text));
        InboundEventRecord inbound = Record(PayloadJson(), ChannelKind.FacebookPage, attempts: 50);

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.DeadLettered, outcome);
        await this._events.Received(1).DeadLetterInboundEventAsync(this._organization, inbound.Id, "retry_exhausted:InvalidOperationException", Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_TokenDisabledAccount_DropsWithoutApplyDeadLetterOrRetry()
    {
        InboundEventRecord inbound = Record(PayloadJson(), ChannelKind.FacebookPage) with { AccountState = ChannelAccountState.Disabled };

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Dropped, outcome);
        await this._events.Received(1).MarkInboundEventProcessedAsync(this._organization, inbound.Id, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Empty(this._inboundMessages.ReceivedCalls());
        Assert.Empty(this._fanOut.ReceivedCalls());
        await this._events.DidNotReceive().DeadLetterInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await this._events.DidNotReceive().ReleaseInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_TokenDisabledAccountMalformedPayload_DropsInsteadOfDeadLettering()
    {
        InboundEventRecord inbound = Record("{not json", ChannelKind.FacebookPage) with { AccountState = ChannelAccountState.Disabled };

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Dropped, outcome);
        await this._events.DidNotReceive().DeadLetterInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_TokenDisabledAccount_LogsOnlyEventIdAndChannelAccountId()
    {
        InboundEventRecord inbound = Record(PayloadJson(), ChannelKind.FacebookPage) with { AccountState = ChannelAccountState.Disabled };

        _ = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        LogEntry entry = Assert.Single(this._logger.Entries);
        Assert.Contains(inbound.Id.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.Contains(inbound.ChannelAccountId.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(ThreadId, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Mid, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Text, entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Process_TokenNeedsReloginAccount_StillApplies()
    {
        _ = this._inboundMessages.ApplyInboundMessageAsync(this._organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>()).Returns(Applied(true));
        InboundEventRecord inbound = Record(PayloadJson(), ChannelKind.FacebookPage) with { AccountState = ChannelAccountState.NeedsRelogin };

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(this._organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Created, outcome);
    }

    private static ApplyInboundResult Applied(bool created) => new(created, Guid.CreateVersion7(), 3, Guid.CreateVersion7(), Nx.Domain.Omnichannel.InboundPlacement.Appended);

    private static InboundEventPayload Payload()
        => new(
            InboundEventPayload.CurrentVersion,
            ThreadId,
            Mid,
            TimestampMs: 1_800_000_000_000,
            Text: Text,
            Placeholder: "[image]",
            Attachments: [new InboundEventAttachment("image")]);

    private static string Serialize(InboundEventPayload payload)
        => JsonSerializer.Serialize(payload, OmnichannelPayloadJsonContext.Default.InboundEventPayload);

    private static string PayloadJson() => Serialize(Payload());

    private static InboundEventRecord Record(string json, ChannelKind kind, int attempts = 0)
        => new()
        {
            OrganizationId = OrganizationId.NewVersion7(),
            Id = Guid.CreateVersion7(),
            ChannelAccountId = Guid.CreateVersion7(),
            ChannelKind = kind,
            ProviderEventKey = "msg:x",
            PayloadJson = json,
            Attempts = attempts,
        };

    private InboundEventProcessor Processor()
        => new(this._events, new InboundEventApplier(this._inboundMessages, this._media, TimeProvider.System, this._logger), this._logger, this._fanOut);
}
