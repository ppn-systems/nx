// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Messages.C2S;
using Nx.Socket.Omnichannel.Messages;
using Xunit;

namespace Nx.Socket.Tests.Omnichannel;

public sealed class SocketSessionSetChannelMessageReactionTests
{
    [Fact]
    public void SetChannelMessageReaction_Populate_RoundTripsTheRequest()
    {
        Guid conversationId = Guid.CreateVersion7();
        Guid messageId = Guid.CreateVersion7();
        using SetChannelMessageReaction req = new();
        ChannelMessageSocketClient.PopulateSetChannelMessageReaction(req, conversationId, messageId, Reaction.Heart);
        using SetChannelMessageReaction copy = SetChannelMessageReaction.Deserialize(req.Serialize());
        Assert.Equal(conversationId, copy.ConversationId);
        Assert.Equal(messageId, copy.MessageId);
        Assert.Equal(Reaction.Heart, copy.Reaction);
    }
}
