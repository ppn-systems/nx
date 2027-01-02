// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Handlers.Mapping;
using Xunit;

namespace Nx.Host.Tests.Omnichannel;

/// <summary>The wire mapper carries the conversation kind, member count and message sender.</summary>
public sealed class OmnichannelGroupWireMapperTests
{
    private static readonly OrganizationId s_organization = new(Guid.CreateVersion7());

    [Fact]
    public void ToWire_Message_CarriesTheSender()
    {
        ChannelMessageWire wire = ConversationWireMapper.ToWire(new ChannelMessageRecord
        {
            OrganizationId = s_organization,
            ConversationId = Guid.CreateVersion7(),
            Id = Guid.CreateVersion7(),
            Direction = MessageDirection.Inbound,
            SenderProviderUserId = "u-7",
            SenderDisplayName = "Lan",
        });

        Assert.Equal("u-7", wire.SenderProviderUserId);
        Assert.Equal("Lan", wire.SenderDisplayName);
    }

    [Fact]
    public void ToWire_Message_SaysThatItsFileWasRemoved_AndNothingForARecalledOne()
    {
        ChannelMessageRecord removed = new()
        {
            OrganizationId = s_organization,
            ConversationId = Guid.CreateVersion7(),
            Id = Guid.CreateVersion7(),
            Direction = MessageDirection.Inbound,
            AttachmentObjectId = Guid.CreateVersion7(),
            RemovedFile = RemovedFileKind.Picture,
        };

        ChannelMessageWire wire = ConversationWireMapper.ToWire(removed);
        ChannelMessageWire recalled = ConversationWireMapper.ToWire(removed with { RecalledAt = DateTimeOffset.UnixEpoch });

        Assert.Equal((RemovedFileKind.Picture, removed.AttachmentObjectId.Value), (wire.RemovedFile, wire.AttachmentObjectId));
        Assert.Equal(RemovedFileKind.None, recalled.RemovedFile);
    }

    [Theory]
    [InlineData(ChannelKind.ZaloPersonal)]
    [InlineData(ChannelKind.FacebookPage)]
    public void ToWire_ConversationSummary_CarriesTheSummaryChannelKind(ChannelKind kind)
    {
        ConversationWire wire = ConversationWireMapper.ToWire(Summary(ChannelConversationKind.Direct, 0) with { ChannelKind = kind });

        Assert.Equal(kind, wire.Channel);
    }

    [Fact]
    public void ToWire_ConversationSummary_WithoutAKind_IsNotLabelledAPlatform()
    {
        ConversationWire wire = ConversationWireMapper.ToWire(Summary(ChannelConversationKind.Direct, 0));

        Assert.Equal(default, wire.Channel);
        Assert.NotEqual(ChannelKind.ZaloPersonal, wire.Channel);
    }

    [Fact]
    public void ToWire_Conversation_CarriesTheReplyDeadlineOfItsPlatform()
    {
        DateTimeOffset customerWrote = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_123);
        ConversationSummary summary = Summary(ChannelConversationKind.Direct, 0) with { ChannelKind = ChannelKind.FacebookPage };

        ConversationWire open = ConversationWireMapper.ToWire(summary with { Conversation = summary.Conversation with { LastInboundAt = customerWrote } });
        ConversationWire neverWritten = ConversationWireMapper.ToGroupEventWire(summary);
        ConversationWire noWindow = ConversationWireMapper.ToWire(summary with { ChannelKind = ChannelKind.ZaloPersonal });

        Assert.Equal(1_800_000_000_123L + 86_400_000L, open.ReplyDeadlineAtUnixMs);
        Assert.Equal(1L, neverWritten.ReplyDeadlineAtUnixMs);
        Assert.Equal(0L, noWindow.ReplyDeadlineAtUnixMs);
    }

    [Fact]
    public void ToWire_Conversation_CarriesKindAndMemberCount()
    {
        ConversationWire wire = ConversationWireMapper.ToWire(Summary(ChannelConversationKind.Group, 42));

        Assert.Equal(ChannelConversationKind.Group, wire.Kind);
        Assert.Equal(42, wire.GroupMemberCount);
    }

    [Fact]
    public void ToGroupEventWire_AlsoCarriesKind()
    {
        ConversationWire wire = ConversationWireMapper.ToGroupEventWire(Summary(ChannelConversationKind.Group, 7));

        Assert.Equal(ChannelConversationKind.Group, wire.Kind);
        Assert.Equal(7, wire.GroupMemberCount);
    }

    [Fact]
    public void ToWire_Conversation_CarriesMarkers()
    {
        DateTimeOffset until = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_123);

        ConversationWire timed = ConversationWireMapper.ToWire(Summary(ChannelConversationKind.Group, 3, new ConversationMarkerState { Pinned = true, MutedUntil = until, ManualUnread = true }));
        ConversationWire forever = ConversationWireMapper.ToWire(Summary(ChannelConversationKind.Group, 3, new ConversationMarkerState { MutedUntil = ConversationMarkerPolicy.MuteForever }));
        ConversationWire none = ConversationWireMapper.ToWire(Summary(ChannelConversationKind.Group, 3));

        Assert.True(timed.Pinned);
        Assert.Equal(1_800_000_000_123L, timed.MutedUntilUnixMs);
        Assert.True(timed.ManualUnread);
        Assert.Equal(-1L, forever.MutedUntilUnixMs);
        Assert.False(forever.Pinned);
        Assert.False(none.Pinned);
        Assert.Equal(0L, none.MutedUntilUnixMs);
        Assert.False(none.ManualUnread);
    }

    [Fact]
    public void ToGroupEventWire_KeepsMarkers_AndStillZeroesReadFields()
    {
        ConversationSummary summary = Summary(ChannelConversationKind.Direct, 0, new ConversationMarkerState { Pinned = true, MutedUntil = ConversationMarkerPolicy.MuteForever, ManualUnread = true }) with
        {
            LastReadSeq = 9,
            UnreadCount = 4,
        };

        ConversationWire wire = ConversationWireMapper.ToGroupEventWire(summary);

        Assert.True(wire.Pinned);
        Assert.Equal(-1L, wire.MutedUntilUnixMs);
        Assert.True(wire.ManualUnread);
        Assert.Equal(0L, wire.LastReadSeq);
        Assert.Equal(0, wire.UnreadCount);
    }

    [Fact]
    public void ToWire_DirectConversation_HasKindDirectAndEmptySender()
    {
        ConversationWire conversation = ConversationWireMapper.ToWire(Summary(ChannelConversationKind.Direct, 0));
        ChannelMessageWire message = ConversationWireMapper.ToWire(new ChannelMessageRecord
        {
            OrganizationId = s_organization,
            ConversationId = Guid.CreateVersion7(),
            Id = Guid.CreateVersion7(),
            Direction = MessageDirection.Inbound,
        });

        Assert.Equal(ChannelConversationKind.Direct, conversation.Kind);
        Assert.Equal(0, conversation.GroupMemberCount);
        Assert.Equal(string.Empty, message.SenderProviderUserId);
        Assert.Equal(string.Empty, message.SenderDisplayName);
    }

    private static ConversationSummary Summary(ChannelConversationKind kind, int members, ConversationMarkerState? marker = null)
        => new()
        {
            Conversation = new ConversationRecord
            {
                OrganizationId = s_organization,
                Id = Guid.CreateVersion7(),
                ChannelAccountId = Guid.CreateVersion7(),
                ContactId = Guid.CreateVersion7(),
                ProviderThreadId = "t-1",
                State = ConversationState.Open,
                Kind = kind,
                GroupMemberCount = members,
            },
            ContactDisplayName = "Nhóm",
            Marker = marker ?? new ConversationMarkerState(),
        };
}
