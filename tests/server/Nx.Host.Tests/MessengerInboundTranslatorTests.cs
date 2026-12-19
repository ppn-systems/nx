// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Contracts.Storage;
using Nx.Domain.Omnichannel;
using Nx.Domain.Storage;
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Omnichannel;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>Pure tests of <see cref="MessengerInboundTranslator"/> (no database).</summary>
public sealed class MessengerInboundTranslatorTests
{
    private const string CdnUrl = "https://cdn.example.com/secret-token/image.jpg";
    private const long Timestamp = 1_800_000_000_000;

    [Fact]
    public void AcceptsInbound_ActiveAccount_ReturnsTrue()
        => Assert.True(MessengerInboundTranslator.AcceptsInbound(Event(Payload()) with { AccountState = ChannelAccountState.Active }));

    [Fact]
    public void AcceptsInbound_DisabledAccount_ReturnsFalse()
        => Assert.False(MessengerInboundTranslator.AcceptsInbound(Event(Payload()) with { AccountState = ChannelAccountState.Disabled }));

    [Theory]
    [InlineData(ChannelAccountState.Connecting)]
    [InlineData(ChannelAccountState.Degraded)]
    [InlineData(ChannelAccountState.NeedsRelogin)]
    public void AcceptsInbound_ConnectingDegradedNeedsRelogin_ReturnsTrue(ChannelAccountState state)
        => Assert.True(MessengerInboundTranslator.AcceptsInbound(Event(Payload()) with { AccountState = state }));

    [Fact]
    public void TryParse_ValidMessage_ReturnsPayload()
    {
        MessengerInboundPayload? payload = MessengerInboundTranslator.TryParse(Event(Payload()), out string error);

        Assert.NotNull(payload);
        Assert.Equal(string.Empty, error);
        Assert.Equal("psid-1", payload.Psid);
    }

    [Fact]
    public void TryParse_UnsupportedVersion_ReturnsUnsupportedPayloadVersion()
    {
        Assert.Null(MessengerInboundTranslator.TryParse(Event(Payload() with { V = 3 }), out string error));
        Assert.Equal("unsupported_payload_version", error);
    }

    [Fact]
    public void TryParse_Version2_IsAccepted()
        => Assert.NotNull(MessengerInboundTranslator.TryParse(Event(Payload() with { V = MessengerInboundPayload.Version2 }), out _));

    [Fact]
    public void Build_V2WithVerifiedMedia_SetsAttachmentFields_AndEmptyBody()
    {
        StorageObjectRecord media = Media(OrganizationId.NewVersion7());
        MessengerInboundPayload payload = Payload() with
        {
            V = MessengerInboundPayload.Version2,
            Text = null,
            Attachments = [new MessengerInboundAttachment("image", null, "image.jpg", media.Id.Value, "image/jpeg", 12)],
        };

        Assert.Equal(media.Id.Value, MessengerInboundTranslator.MediaObjectId(payload));
        InboundMessageInput input = MessengerInboundTranslator.Build(Event(payload), payload, new FakeTimeProvider(), media);

        Assert.Equal(string.Empty, input.Body);
        Assert.Equal(media.Id.Value, input.AttachmentObjectId);
        Assert.Equal("stored.jpg", input.AttachmentFileName);
        Assert.Equal("image/jpeg", input.AttachmentContentType);
        Assert.Equal(1234, input.AttachmentSizeBytes);
    }

    [Fact]
    public void Build_V1WithUrl_NeverCopiesUrl_AndKeepsPlaceholder()
    {
        MessengerInboundPayload payload = Payload() with { Text = null, Attachments = [new MessengerInboundAttachment("image", CdnUrl)] };

        Assert.Equal(Guid.Empty, MessengerInboundTranslator.MediaObjectId(payload));
        InboundMessageInput input = MessengerInboundTranslator.Build(Event(payload), payload, new FakeTimeProvider(), null);

        Assert.Equal("[image]", input.Body);
        Assert.Null(input.AttachmentObjectId);
        Assert.DoesNotContain(CdnUrl, input.AttachmentFileName, StringComparison.Ordinal);
    }

    internal static StorageObjectRecord Media(OrganizationId organizationId)
        => new()
        {
            OrganizationId = organizationId,
            Id = StorageObjectId.NewVersion7(),
            UploaderId = default,
            Purpose = StorageObjectPurpose.OmniMedia,
            ObjectKey = "k",
            OriginalFileName = "stored.jpg",
            ContentType = "image/jpeg",
            SizeBytes = 1234,
            Status = StorageObjectStatus.Committed,
            CreatedAt = DateTimeOffset.UnixEpoch,
            CommittedAt = DateTimeOffset.UnixEpoch,
        };

    [Fact]
    public void TryParse_EmptyMid_ReturnsInvalidPayload()
    {
        Assert.Null(MessengerInboundTranslator.TryParse(Event(Payload() with { Mid = string.Empty }), out string error));
        Assert.Equal("invalid_payload", error);
    }

    [Fact]
    public void TryParse_EmptyPsid_ReturnsInvalidPayload()
    {
        Assert.Null(MessengerInboundTranslator.TryParse(Event(Payload() with { Psid = string.Empty }), out string error));
        Assert.Equal("invalid_payload", error);
    }

    [Fact]
    public void TryParse_MalformedJson_ReturnsInvalidPayload()
    {
        InboundEventRecord inbound = Event(Payload());
        inbound = inbound with { PayloadJson = "{not json" };

        Assert.Null(MessengerInboundTranslator.TryParse(inbound, out string error));
        Assert.Equal("invalid_payload", error);
    }

    [Theory]
    [InlineData("echo")]
    [InlineData("")]
    public void TryParse_NonMessageKind_ReturnsInvalidPayloadKind(string kind)
    {
        Assert.Null(MessengerInboundTranslator.TryParse(Event(Payload() with { Kind = kind }), out string error));
        Assert.Equal("invalid_payload_kind", error);
    }

    [Fact]
    public void Build_MapsThreadUserMessageAndTimestamp()
    {
        InboundEventRecord inbound = Event(Payload());

        InboundMessageInput input = MessengerInboundTranslator.Build(inbound, Payload(), new FakeTimeProvider(), null);

        Assert.Equal(inbound.ChannelAccountId, input.ChannelAccountId);
        Assert.Equal("psid-1", input.ProviderThreadId);
        Assert.Equal("psid-1", input.ProviderUserId);
        Assert.Equal("psid-1", input.DisplayName);
        Assert.Equal("mid-1", input.ProviderMessageId);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(Timestamp), input.SentAt);
        Assert.False(input.IsSelf);
        Assert.Equal("hello", input.Body);
        Assert.Null(input.AttachmentObjectId);
    }

    [Fact]
    public void Build_ZeroTimestamp_UsesTheInjectedClock()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero));

        InboundMessageInput input = MessengerInboundTranslator.Build(Event(Payload()), Payload() with { TimestampMs = 0 }, time, null);

        Assert.Equal(time.GetUtcNow(), input.SentAt);
    }

    [Fact]
    public void Build_TextWins_OverAttachments()
    {
        MessengerInboundPayload payload = Payload() with { Attachments = [new MessengerInboundAttachment("image", CdnUrl)] };

        Assert.Equal("hello", MessengerInboundTranslator.Build(Event(payload), payload, new FakeTimeProvider(), null).Body);
    }

    [Fact]
    public void Build_NoTextWithImage_UsesTypedPlaceholder()
    {
        MessengerInboundPayload payload = Payload() with { Text = null, Attachments = [new MessengerInboundAttachment("image", CdnUrl)] };

        Assert.Equal("[image]", MessengerInboundTranslator.Build(Event(payload), payload, new FakeTimeProvider(), null).Body);
    }

    [Fact]
    public void Build_NoTextNoAttachments_UsesMessagePlaceholder()
    {
        MessengerInboundPayload payload = Payload() with { Text = null };

        Assert.Equal("[message]", MessengerInboundTranslator.Build(Event(payload), payload, new FakeTimeProvider(), null).Body);
    }

    [Fact]
    public void Build_NeverCopiesAttachmentUrlIntoAnyInputField()
    {
        MessengerInboundPayload payload = Payload() with { Text = null, Attachments = [new MessengerInboundAttachment("image", CdnUrl)] };

        InboundMessageInput input = MessengerInboundTranslator.Build(Event(payload), payload, new FakeTimeProvider(), null);

        Assert.DoesNotContain(CdnUrl, input.Body, StringComparison.Ordinal);
        Assert.DoesNotContain(CdnUrl, input.AttachmentFileName, StringComparison.Ordinal);
        Assert.DoesNotContain(CdnUrl, input.AttachmentContentType, StringComparison.Ordinal);
        Assert.DoesNotContain(CdnUrl, input.DisplayName, StringComparison.Ordinal);
        Assert.Null(input.AvatarUrl);
    }

    [Fact]
    public void Build_ReplyToMid_MapsToQuotedProviderMessageId()
    {
        MessengerInboundPayload payload = Payload() with { ReplyToMid = "mid-0" };

        Assert.Equal("mid-0", MessengerInboundTranslator.Build(Event(payload), payload, new FakeTimeProvider(), null).QuotedProviderMessageId);
    }

    [Fact]
    public void Build_NoReplyTo_LeavesQuoteEmpty()
        => Assert.Equal(string.Empty, MessengerInboundTranslator.Build(Event(Payload()), Payload(), new FakeTimeProvider(), null).QuotedProviderMessageId);

    internal static MessengerInboundPayload Payload()
        => new(MessengerInboundPayload.Version1, "page-1", "psid-1", "mid-1", Timestamp, MessengerInboundPayload.KindMessage, "hello", new List<MessengerInboundAttachment>());

    internal static InboundEventRecord Event(MessengerInboundPayload payload)
        => new()
        {
            OrganizationId = OrganizationId.NewVersion7(),
            Id = Guid.CreateVersion7(),
            ChannelAccountId = Guid.CreateVersion7(),
            ProviderEventKey = "msg:" + payload.Mid,
            PayloadJson = JsonSerializer.Serialize(payload, OmnichannelPayloadJsonContext.Default.MessengerInboundPayload),
            ChannelKind = Nx.Contracts.Omnichannel.ChannelKind.FacebookPage,
        };
}
