// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Messages.C2S;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Handlers.Mapping;
using Xunit;

namespace Nx.Host.Tests.Omnichannel;

/// <summary>The send packet's mentions reach the command unchanged; a packet without mentions maps to an empty list.</summary>
public sealed class OmnichannelOutboundMentionWireMapperTests
{
    [Fact]
    public void ToSendChannelMessageCommand_MapsMentions()
    {
        using SendChannelMessage packet = new()
        {
            ConversationId = Guid.CreateVersion7(),
            ClientMessageId = Guid.CreateVersion7(),
            Body = "@An @Bình xin chào",
            Mentions =
            [
                new ChannelMentionWire { ProviderUserId = "u-1", Offset = 0, Length = 3 },
                new ChannelMentionWire { ProviderUserId = "u-2", Offset = 4, Length = 5 },
            ],
        };

        SendChannelMessageCommand command = ConversationWireMapper.ToSendChannelMessageCommand(packet);

        Assert.Equal([new ChannelMention("u-1", 0, 3), new ChannelMention("u-2", 4, 5)], command.Mentions);
        Assert.Equal(packet.Body, command.Body);
    }

    [Fact]
    public void ToSendChannelMessageCommand_EmptyMentionsMapToAnEmptyList()
    {
        using SendChannelMessage packet = new() { Body = "xin chào" };
        using SendChannelMessage nullMentions = new() { Body = "xin chào", Mentions = null! };

        Assert.Empty(ConversationWireMapper.ToSendChannelMessageCommand(packet).Mentions);
        Assert.Empty(ConversationWireMapper.ToSendChannelMessageCommand(nullMentions).Mentions);
    }
}
