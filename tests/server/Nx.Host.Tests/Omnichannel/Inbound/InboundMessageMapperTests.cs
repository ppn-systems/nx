// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Microsoft.Extensions.Time.Testing;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Storage;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Storage;
using Nx.Host.Omnichannel;
using Nx.Infrastructure.Omnichannel;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Inbound;

/// <summary>Pure mapping of the neutral payload to the inbox input (no database).</summary>
public sealed class InboundMessageMapperTests
{
    private const string SourceUrl = "https://cdn.example.com/secret-token/image.jpg";
    private const long Timestamp = 1_800_000_000_000;

    private static readonly Guid s_account = Guid.CreateVersion7();

    [Fact]
    public void Direct_MapsThreadContactMessageAndTimestamp()
    {
        InboundMessageInput input = Map(Payload() with { ClientMessageId = "c-1" });

        Assert.Equal(s_account, input.ChannelAccountId);
        Assert.Equal(ChannelConversationKind.Direct, input.Kind);
        Assert.Equal("t-1", input.ProviderThreadId);
        Assert.Equal("t-1", input.ProviderUserId);
        Assert.Equal("Khách", input.DisplayName);
        Assert.Equal("m-1", input.ProviderMessageId);
        Assert.Equal("c-1", input.ProviderCliMessageId);
        Assert.Equal("hello", input.Body);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(Timestamp), input.SentAt);
        Assert.False(input.IsSelf);
        Assert.Equal(0, input.GroupMemberCount);
        Assert.Equal(string.Empty, input.SenderProviderUserId);
        Assert.Equal(string.Empty, input.SenderDisplayName);
        Assert.Equal(string.Empty, input.QuotedProviderMessageId);
        Assert.Null(input.AttachmentObjectId);
    }

    [Fact]
    public void Direct_OwnMessage_GivesNoName()
    {
        InboundMessageInput input = Map(Payload() with { IsSelf = true, ContactName = "Tôi" });

        Assert.True(input.IsSelf);
        Assert.Equal(string.Empty, input.DisplayName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Direct_BlankName_GivesNoName(string name)
        => Assert.Equal(string.Empty, Map(Payload() with { ContactName = name }).DisplayName);

    [Fact]
    public void Group_WithTitle_NamesTheGroupAndKeepsTheSender()
    {
        InboundMessageInput input = Map(Group("Nhóm bán hàng"));

        Assert.Equal(ChannelConversationKind.Group, input.Kind);
        Assert.Equal("t-1", input.ProviderThreadId);
        Assert.Equal(GroupIdentityKey.For("t-1"), input.ProviderUserId);
        Assert.Equal("Nhóm bán hàng", input.DisplayName);
        Assert.Equal("u-7", input.SenderProviderUserId);
        Assert.Equal("Lan", input.SenderDisplayName);
        Assert.Equal(42, input.GroupMemberCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void Group_WithoutTitle_KeepsAnEmptyName(string? title)
        => Assert.Equal(string.Empty, Map(Group(title)).DisplayName);

    [Fact]
    public void Group_NegativeMemberCount_IsClampedToZero()
        => Assert.Equal(0, Map(Group("N") with { GroupMemberCount = -5 }).GroupMemberCount);

    [Fact]
    public void Group_OwnMessage_HasNoSenderName()
        => Assert.Equal(string.Empty, Map(Group("N") with { IsSelf = true }).SenderDisplayName);

    [Fact]
    public void VerifiedMedia_SetsAttachmentFields_AndAnEmptyBody()
    {
        StorageObjectRecord media = Media(OrganizationId.NewVersion7());
        InboundEventPayload payload = Payload() with
        {
            Text = null,
            Placeholder = "[chat.photo]",
            Attachments = [new InboundEventAttachment("image", "image.jpg", media.Id.Value, "image/jpeg", 12)],
        };

        Assert.Equal(media.Id.Value, InboundMessageMapper.MediaObjectId(payload));
        InboundMessageInput input = InboundMessageMapper.Map(s_account, payload, TimeProvider.System, media);

        Assert.Equal(string.Empty, input.Body);
        Assert.Equal(media.Id.Value, input.AttachmentObjectId);
        Assert.Equal("stored.jpg", input.AttachmentFileName);
        Assert.Equal("image/jpeg", input.AttachmentContentType);
        Assert.Equal(1234, input.AttachmentSizeBytes);
    }

    [Fact]
    public void Text_WinsOverThePlaceholder()
        => Assert.Equal("hello", Map(Payload() with { Placeholder = "[chat.photo]" }).Body);

    [Fact]
    public void NoTextNoMedia_UsesThePlaceholder_AndNeverCopiesTheSourceUrl()
    {
        InboundEventPayload payload = Payload() with
        {
            Text = null,
            Placeholder = "[chat.photo]",
            Attachments = [new InboundEventAttachment("image", SourceUrl: SourceUrl)],
        };

        Assert.Equal(Guid.Empty, InboundMessageMapper.MediaObjectId(payload));
        InboundMessageInput input = Map(payload);

        Assert.Equal("[chat.photo]", input.Body);
        Assert.Null(input.AttachmentObjectId);
        Assert.DoesNotContain(SourceUrl, input.ToString(), StringComparison.Ordinal);
        Assert.Null(input.AvatarUrl);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void BlankPlaceholder_FallsBackToUnsupported(string placeholder)
        => Assert.Equal(MessagePlaceholders.Unsupported, Map(Payload() with { Text = null, Placeholder = placeholder }).Body);

    [Fact]
    public void QuotedId_IsMapped()
        => Assert.Equal("m-0", Map(Payload() with { QuotedMessageId = "m-0" }).QuotedProviderMessageId);

    [Fact]
    public void ZeroTimestamp_UsesTheInjectedClock()
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero));

        InboundMessageInput input = InboundMessageMapper.Map(s_account, Payload() with { TimestampMs = 0 }, time, media: null);

        Assert.Equal(time.GetUtcNow(), input.SentAt);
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

    private static InboundMessageInput Map(InboundEventPayload payload)
        => InboundMessageMapper.Map(s_account, payload, TimeProvider.System, media: null);

    private static InboundEventPayload Payload()
        => new(InboundEventPayload.CurrentVersion, "t-1", "m-1", ContactName: "Khách", TimestampMs: Timestamp, Text: "hello");

    private static InboundEventPayload Group(string? title)
        => Payload() with { ContactName = string.Empty, IsGroup = true, GroupName = title, GroupMemberCount = 42, SenderId = "u-7", SenderName = "Lan" };
}
