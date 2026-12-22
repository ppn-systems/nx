// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Accounts;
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
        _ = _inboundMessages.ApplyInboundMessageAsync(_organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>()).Returns(applied);
        InboundEventRecord inbound = Record(PayloadJson(), kind);

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(_organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Created, outcome);
        _ = await _inboundMessages.Received(1).ApplyInboundMessageAsync(
            _organization,
            Arg.Is<InboundMessageInput>(i =>
                i.ChannelAccountId == inbound.ChannelAccountId
                && i.ProviderThreadId == ThreadId
                && i.ProviderUserId == ThreadId
                && i.ProviderMessageId == Mid
                && i.Body == Text
                && !i.IsSelf
                && i.AttachmentObjectId == null),
            Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await _events.Received(1).MarkInboundEventProcessedAsync(_organization, inbound.Id, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await _fanOut.Received(1).PublishCommittedAsync(_organization, applied, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Empty(_media.ReceivedCalls());
    }

    [Fact]
    public async Task Process_MediaOfAnotherOrganization_IsIgnored()
    {
        OrganizationId other = OrganizationId.NewVersion7();
        StorageObjectRecord foreign = InboundMessageMapperTests.Media(other);
        _ = _media.GetMediaObjectAsync(other, foreign.Id.Value, Arg.Any<CancellationToken>()).Returns(foreign);
        _ = _inboundMessages.ApplyInboundMessageAsync(_organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>()).Returns(Applied(true));
        string json = Serialize(Payload() with { Text = null, Attachments = [new InboundEventAttachment("image", ObjectId: foreign.Id.Value)] });

        _ = await this.Processor().ProcessAsync(_organization, Record(json, ChannelKind.FacebookPage), CancellationToken.None).ConfigureAwait(true);

        _ = await _media.Received(1).GetMediaObjectAsync(_organization, foreign.Id.Value, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await _inboundMessages.Received(1).ApplyInboundMessageAsync(
            _organization, Arg.Is<InboundMessageInput>(i => i.AttachmentObjectId == null && i.Body == "[image]"), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_DisabledQrLoginAccount_StillApplies()
    {
        _ = _inboundMessages.ApplyInboundMessageAsync(_organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>()).Returns(Applied(true));
        InboundEventRecord inbound = Record(PayloadJson(), ChannelKind.ZaloPersonal) with { AccountState = ChannelAccountState.Disabled };

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(_organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Created, outcome);
    }

    [Fact]
    public async Task Process_SourceUrlStillPresent_LogsOnlyTheEventId_AndApplies()
    {
        _ = _inboundMessages.ApplyInboundMessageAsync(_organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>()).Returns(Applied(true));
        string json = Serialize(Payload() with { Text = null, Attachments = [new InboundEventAttachment("image", SourceUrl: Url)] });
        InboundEventRecord inbound = Record(json, ChannelKind.FacebookPage);

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(_organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Created, outcome);
        LogEntry entry = Assert.Single(_logger.Entries);
        Assert.Contains(inbound.Id.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Url, entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Process_TokenAccountReplay_DoesNotFanOut()
    {
        _ = _inboundMessages.ApplyInboundMessageAsync(_organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>()).Returns(Applied(false));

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(_organization, Record(PayloadJson(), ChannelKind.FacebookPage), CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Replayed, outcome);
        Assert.Empty(_fanOut.ReceivedCalls());
    }

    [Fact]
    public async Task Process_UnknownKind_DeadLettersWithUnsupportedChannelKind()
    {
        InboundEventRecord inbound = Record(PayloadJson(), (ChannelKind)99);

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(_organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.DeadLettered, outcome);
        await _events.Received(1).DeadLetterInboundEventAsync(_organization, inbound.Id, "unsupported_channel_kind", Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Empty(_inboundMessages.ReceivedCalls());
        await _events.DidNotReceiveWithAnyArgs().MarkInboundEventProcessedAsync(default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_TokenAccountTransientApplyFailure_ReleasesWithTypeNameOnly()
    {
        _ = _inboundMessages
            .ApplyInboundMessageAsync(_organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(Text + ThreadId + Mid + Url));
        InboundEventRecord inbound = Record(PayloadJson(), ChannelKind.FacebookPage, attempts: 1);

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(_organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Failed, outcome);
        await _events.Received(1).ReleaseInboundEventAsync(
            _organization, inbound.Id, nameof(InvalidOperationException), TimeSpan.FromSeconds(30), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        string[] secrets = [Text, ThreadId, Mid, Url];
        IEnumerable<string> sent = _events.ReceivedCalls().SelectMany(c => c.GetArguments()).OfType<string>();
        foreach (string secret in secrets)
        {
            Assert.DoesNotContain(sent, s => s.Contains(secret, StringComparison.Ordinal));
            Assert.DoesNotContain(_logger.Entries, e => e.Message.Contains(secret, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Process_TokenAccountOnLastAttempt_DeadLettersRetryExhausted()
    {
        _ = _inboundMessages
            .ApplyInboundMessageAsync(_organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException(Text));
        InboundEventRecord inbound = Record(PayloadJson(), ChannelKind.FacebookPage, attempts: 50);

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(_organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.DeadLettered, outcome);
        await _events.Received(1).DeadLetterInboundEventAsync(_organization, inbound.Id, "retry_exhausted:InvalidOperationException", Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_TokenDisabledAccount_DropsWithoutApplyDeadLetterOrRetry()
    {
        InboundEventRecord inbound = Record(PayloadJson(), ChannelKind.FacebookPage) with { AccountState = ChannelAccountState.Disabled };

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(_organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Dropped, outcome);
        await _events.Received(1).MarkInboundEventProcessedAsync(_organization, inbound.Id, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Empty(_inboundMessages.ReceivedCalls());
        Assert.Empty(_fanOut.ReceivedCalls());
        await _events.DidNotReceive().DeadLetterInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        await _events.DidNotReceive().ReleaseInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_TokenDisabledAccountMalformedPayload_DropsInsteadOfDeadLettering()
    {
        InboundEventRecord inbound = Record("{not json", ChannelKind.FacebookPage) with { AccountState = ChannelAccountState.Disabled };

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(_organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Dropped, outcome);
        await _events.DidNotReceive().DeadLetterInboundEventAsync(Arg.Any<OrganizationId>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task Process_TokenDisabledAccount_LogsOnlyEventIdAndChannelAccountId()
    {
        InboundEventRecord inbound = Record(PayloadJson(), ChannelKind.FacebookPage) with { AccountState = ChannelAccountState.Disabled };

        _ = await this.Processor().ProcessAsync(_organization, inbound, CancellationToken.None).ConfigureAwait(true);

        LogEntry entry = Assert.Single(_logger.Entries);
        Assert.Contains(inbound.Id.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.Contains(inbound.ChannelAccountId.ToString(), entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(ThreadId, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Mid, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Text, entry.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ChannelAccountState.Connecting)]
    [InlineData(ChannelAccountState.Degraded)]
    [InlineData(ChannelAccountState.NeedsRelogin)]
    public async Task Process_TokenAccountNotDisabled_StillApplies(ChannelAccountState state)
    {
        _ = _inboundMessages.ApplyInboundMessageAsync(_organization, Arg.Any<InboundMessageInput>(), Arg.Any<CancellationToken>()).Returns(Applied(true));
        InboundEventRecord inbound = Record(PayloadJson(), ChannelKind.FacebookPage) with { AccountState = state };

        InboundEventOutcome outcome = await this.Processor().ProcessAsync(_organization, inbound, CancellationToken.None).ConfigureAwait(true);

        Assert.Equal(InboundEventOutcome.Created, outcome);
    }

    private static ApplyInboundResult Applied(bool created) => new(created, Guid.CreateVersion7(), 3, Guid.CreateVersion7(), InboundPlacement.Appended);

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
        => new(_events, new InboundEventApplier(_inboundMessages, _media, TimeProvider.System, _logger), _logger, _fanOut, InboundRetryPolicy.Default);
}
