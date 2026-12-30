// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Messages.C2S;
using Nx.Socket.Omnichannel;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionReactMessageTests
{
    [Fact]
    public void ReactMessage_Populate_RoundTripsTheRequest()
    {
        Assert.Equal(OmnichannelOpCode.ReactMessage, ReactMessage.StaticOpCode);
        Assert.Equal(0x4064, ReactMessage.StaticOpCode);
        Guid conversationId = Guid.CreateVersion7();
        Guid messageId = Guid.CreateVersion7();
        using ReactMessage req = new();
        ChannelMessageSocketClient.PopulateReactMessage(req, conversationId, messageId, Reaction.Heart);
        using ReactMessage copy = ReactMessage.Deserialize(req.Serialize());
        Assert.Equal(conversationId, copy.ConversationId);
        Assert.Equal(messageId, copy.MessageId);
        Assert.Equal(Reaction.Heart, copy.Reaction);
    }
}
