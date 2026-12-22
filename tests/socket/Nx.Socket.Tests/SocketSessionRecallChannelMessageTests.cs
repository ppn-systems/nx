// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages.C2S;
using Nx.Socket.Omnichannel;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionRecallChannelMessageTests
{
    [Fact]
    public void RecallChannelMessage_Populate_RoundTrips()
    {
        Assert.Equal(OmnichannelOpCode.RecallChannelMessage, RecallChannelMessage.StaticOpCode);
        Assert.Equal(0x4065, RecallChannelMessage.StaticOpCode);
        Guid conversationId = Guid.CreateVersion7();
        Guid messageId = Guid.CreateVersion7();
        using RecallChannelMessage req = new();
        ChannelMessageSocketClient.PopulateRecallChannelMessage(req, conversationId, messageId);
        using RecallChannelMessage copy = RecallChannelMessage.Deserialize(req.Serialize());
        Assert.Equal(conversationId, copy.ConversationId);
        Assert.Equal(messageId, copy.MessageId);
    }
}
