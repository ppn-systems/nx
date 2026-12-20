// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel;
using Nx.Handlers.Internal;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>The wire mapper carries the conversation kind, member count and message sender.</summary>
public sealed class OmnichannelGroupWireMapperTests
{
    private static readonly OrganizationId s_organization = new(Guid.CreateVersion7());

    [Fact]
    public void ToWire_Message_CarriesTheSender()
    {
        ChannelMessageWire wire = OmnichannelWireMapper.ToWire(new ChannelMessageRecord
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
    public void ToWire_Conversation_CarriesKindAndMemberCount()
    {
        ConversationWire wire = OmnichannelWireMapper.ToWire(Summary(ChannelConversationKind.Group, 42));

        Assert.Equal(ChannelConversationKind.Group, wire.Kind);
        Assert.Equal(42, wire.GroupMemberCount);
    }

    [Fact]
    public void ToGroupEventWire_AlsoCarriesKind()
    {
        ConversationWire wire = OmnichannelWireMapper.ToGroupEventWire(Summary(ChannelConversationKind.Group, 7));

        Assert.Equal(ChannelConversationKind.Group, wire.Kind);
        Assert.Equal(7, wire.GroupMemberCount);
    }

    [Fact]
    public void ToWire_DirectConversation_HasKindDirectAndEmptySender()
    {
        ConversationWire conversation = OmnichannelWireMapper.ToWire(Summary(ChannelConversationKind.Direct, 0));
        ChannelMessageWire message = OmnichannelWireMapper.ToWire(new ChannelMessageRecord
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

    private static ConversationSummary Summary(ChannelConversationKind kind, int members)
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
        };
}
