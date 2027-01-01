// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel.Messages.C2S;
using Nx.Socket.Omnichannel.Messages;
using Xunit;

namespace Nx.Socket.Tests.Omnichannel;

public sealed class SocketSessionRecallChannelMessageTests
{
    [Fact]
    public void RecallChannelMessage_Populate_RoundTrips()
    {
        Guid conversationId = Guid.CreateVersion7();
        Guid messageId = Guid.CreateVersion7();
        using RecallChannelMessage req = new();
        ChannelMessageSocketClient.PopulateRecallChannelMessage(req, conversationId, messageId);
        using RecallChannelMessage copy = RecallChannelMessage.Deserialize(req.Serialize());
        Assert.Equal(conversationId, copy.ConversationId);
        Assert.Equal(messageId, copy.MessageId);
    }
}
