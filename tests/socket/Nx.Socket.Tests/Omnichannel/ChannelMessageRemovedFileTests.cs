// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Socket.Omnichannel.Messages;
using Xunit;

namespace Nx.Socket.Tests.Omnichannel;

/// <summary>The copy of a customer message keeps that its file was removed.</summary>
public sealed class ChannelMessageRemovedFileTests
{
    [Theory]
    [InlineData(RemovedFileKind.None)]
    [InlineData(RemovedFileKind.Picture)]
    [InlineData(RemovedFileKind.File)]
    public void CopyChannelMessage_CarriesTheRemovedFile(RemovedFileKind kind)
    {
        using LoadOlderConversationHistoryReply reply = new() { Messages = [new ChannelMessageWire { RemovedFile = kind }] };

        ChannelMessageSnapshot copy = Assert.Single(ChannelMessageSocketClient.CopyConversationHistory(reply).Messages);

        Assert.Equal(kind, copy.RemovedFile);
    }
}
