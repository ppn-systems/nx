// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Storage;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Storage;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Messaging;

public sealed class OutboundMessageRulesTests
{
    private static readonly Guid s_conversation = Guid.CreateVersion7();
    private static readonly Guid s_client = Guid.CreateVersion7();
    private static readonly MemberId s_caller = MemberId.NewVersion7();

    [Theory]
    [InlineData(false, false, "hi", false, false, false)]
    [InlineData(true, false, "hi", false, false, false)]
    [InlineData(true, true, "hi", false, false, true)]
    [InlineData(true, true, "", false, false, false)]
    [InlineData(true, true, "", true, false, true)]
    [InlineData(true, true, "", true, true, false)]
    [InlineData(true, true, "hi", true, true, false)]
    [InlineData(true, true, "hi", true, false, true)]
    [InlineData(true, true, "hi", false, true, true)]
    public void IsValidSend_DecisionTable(bool conversationSet, bool clientSet, string body, bool hasAttachment, bool hasQuote, bool expected)
    {
        Guid conversation = conversationSet ? s_conversation : Guid.Empty;
        Guid client = clientSet ? s_client : Guid.Empty;
        Assert.Equal(expected, OutboundMessageRules.IsValidSend(conversation, client, body, hasAttachment, hasQuote));
    }

    [Fact]
    public void IsValidSend_BodyLengthBoundary()
    {
        Assert.True(OutboundMessageRules.IsValidSend(s_conversation, s_client, new string('a', 4000), false, false));
        Assert.False(OutboundMessageRules.IsValidSend(s_conversation, s_client, new string('a', 4001), false, false));
    }

    [Theory]
    [InlineData(false, true, 1, false)]
    [InlineData(true, false, 1, false)]
    [InlineData(true, true, 0, false)]
    [InlineData(true, true, 1, true)]
    [InlineData(true, true, 4000, true)]
    [InlineData(true, true, 4001, false)]
    public void IsValidNote_DecisionTable(bool conversationSet, bool clientSet, int length, bool expected)
    {
        Guid conversation = conversationSet ? s_conversation : Guid.Empty;
        Guid client = clientSet ? s_client : Guid.Empty;
        Assert.Equal(expected, OutboundMessageRules.IsValidNote(conversation, client, new string('a', length)));
    }

    [Fact]
    public void IsQuotable_DecisionTable()
    {
        ChannelCapabilities zalo = ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal);
        ChannelCapabilities messenger = ChannelCapabilitiesTable.For(ChannelKind.FacebookPage);
        ChannelCapabilities none = new(ChannelKind.FacebookPage, null, null, [], AccountLinking.None, false, false, false, false, ChannelHistoryPaging.None, ExternalAccountIdFormat.Any, false);
        ChannelMessageRecord valid = Message(s_conversation, MessageDirection.Outbound, null, "m", "c");
        Assert.True(OutboundMessageRules.IsQuotable(valid, s_conversation, zalo));
        Assert.False(OutboundMessageRules.IsQuotable(valid, Guid.CreateVersion7(), zalo));
        Assert.False(OutboundMessageRules.IsQuotable(Message(s_conversation, MessageDirection.InternalNote, null, "m", "c"), s_conversation, zalo));
        Assert.False(OutboundMessageRules.IsQuotable(Message(s_conversation, MessageDirection.Outbound, DateTimeOffset.UnixEpoch, "m", "c"), s_conversation, zalo));
        Assert.False(OutboundMessageRules.IsQuotable(Message(s_conversation, MessageDirection.Outbound, null, null, "c"), s_conversation, zalo));
        Assert.False(OutboundMessageRules.IsQuotable(Message(s_conversation, MessageDirection.Outbound, null, "m", null), s_conversation, zalo));

        // Messenger names a message by one id, and a platform that carries no quote takes none.
        Assert.True(OutboundMessageRules.IsQuotable(Message(s_conversation, MessageDirection.Outbound, null, "m", null), s_conversation, messenger));
        Assert.False(OutboundMessageRules.IsQuotable(Message(s_conversation, MessageDirection.Outbound, null, null, null), s_conversation, messenger));
        Assert.False(OutboundMessageRules.IsQuotable(valid, s_conversation, none));
    }

    [Fact]
    public void HasProviderIds_RequiresBoth()
    {
        Assert.True(OutboundMessageRules.HasProviderIds(Message(s_conversation, MessageDirection.Inbound, null, "m", "c")));
        Assert.False(OutboundMessageRules.HasProviderIds(Message(s_conversation, MessageDirection.Inbound, null, "", "c")));
        Assert.False(OutboundMessageRules.HasProviderIds(Message(s_conversation, MessageDirection.Inbound, null, "m", "")));
    }

    [Fact]
    public void IsSendableStoredAttachment_DecisionTable()
    {
        MemberId other = MemberId.NewVersion7();
        RoomId room = new(Guid.CreateVersion7());
        Assert.False(OutboundMessageRules.IsSendableStoredAttachment(Stored(StorageObjectPurpose.ChatAttachment, "image/png", other: false, status: StorageObjectStatus.Pending), s_caller));
        Assert.False(OutboundMessageRules.IsSendableStoredAttachment(Stored(StorageObjectPurpose.ChatAttachment, "text/plain"), s_caller));
        Assert.True(OutboundMessageRules.IsSendableStoredAttachment(Stored(StorageObjectPurpose.ChatAttachment, "IMAGE/PNG"), s_caller));
        Assert.True(OutboundMessageRules.IsSendableStoredAttachment(Stored(StorageObjectPurpose.ChatAttachment, "application/pdf"), s_caller));
        Assert.True(OutboundMessageRules.IsSendableStoredAttachment(Stored(StorageObjectPurpose.OmniMedia, "application/pdf", other: true), s_caller));
        Assert.False(OutboundMessageRules.IsSendableStoredAttachment(Stored(StorageObjectPurpose.ChatAttachment, "image/png", room: room), s_caller));
        Assert.False(OutboundMessageRules.IsSendableStoredAttachment(Stored(StorageObjectPurpose.ChatAttachment, "image/png", other: true), s_caller));
        Assert.False(OutboundMessageRules.IsSendableStoredAttachment(Stored(StorageObjectPurpose.UserAvatar, "image/png"), s_caller));
        Assert.NotEqual(other, s_caller);
    }

    [Fact]
    public void RequiresMediaReadCheck_OnlyForOmniMedia()
    {
        Assert.True(OutboundMessageRules.RequiresMediaReadCheck(Stored(StorageObjectPurpose.OmniMedia, "image/png")));
        Assert.False(OutboundMessageRules.RequiresMediaReadCheck(Stored(StorageObjectPurpose.ChatAttachment, "image/png")));
    }

    private static ChannelMessageRecord Message(Guid conversation, MessageDirection direction, DateTimeOffset? recalledAt, string? providerId, string? cliId)
        => new()
        {
            OrganizationId = OrganizationId.NewVersion7(),
            ConversationId = conversation,
            Id = Guid.CreateVersion7(),
            Direction = direction,
            RecalledAt = recalledAt,
            ProviderMessageId = providerId,
            ProviderCliMessageId = cliId,
        };

    private static StorageObjectRecord Stored(
        StorageObjectPurpose purpose,
        string contentType,
        bool other = false,
        RoomId? room = null,
        StorageObjectStatus status = StorageObjectStatus.Committed)
        => new()
        {
            OrganizationId = OrganizationId.NewVersion7(),
            Id = StorageObjectId.NewVersion7(),
            UploaderId = other ? MemberId.NewVersion7() : s_caller,
            RoomId = room,
            Purpose = purpose,
            ObjectKey = "k",
            OriginalFileName = "f",
            ContentType = contentType,
            Status = status,
        };
}
