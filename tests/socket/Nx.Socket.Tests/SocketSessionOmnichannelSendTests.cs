// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Omnichannel.Messages.C2S;
using Nx.Socket.Omnichannel;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionOmnichannelSendTests
{
    [Fact]
    public void SendChannelMessage_WithAttachment_SetsAttachmentObjectId()
    {
        Assert.Equal(OmnichannelOpCode.SendChannelMessage, SendChannelMessage.StaticOpCode);
        Guid conversation = Guid.CreateVersion7();
        Guid client = Guid.CreateVersion7();
        Guid attachment = Guid.CreateVersion7();
        using SendChannelMessage req = new();

        ChannelMessageSocketClient.PopulateSendChannelMessage(req, conversation, client, string.Empty, attachment, [], null);

        using SendChannelMessage copy = SendChannelMessage.Deserialize(req.Serialize());
        Assert.Equal(conversation, copy.ConversationId);
        Assert.Equal(client, copy.ClientMessageId);
        Assert.Equal(attachment, copy.AttachmentObjectId);
    }

    [Fact]
    public void SendChannelMessage_WithoutAttachment_SendsEmptyGuid()
    {
        using SendChannelMessage req = new();

        ChannelMessageSocketClient.PopulateSendChannelMessage(req, Guid.CreateVersion7(), Guid.CreateVersion7(), "xin chào", null, [], null);

        using SendChannelMessage copy = SendChannelMessage.Deserialize(req.Serialize());
        Assert.Equal(Guid.Empty, copy.AttachmentObjectId);
        Assert.Equal("xin chào", copy.Body);
    }

    [Fact]
    public void SendChannelMessage_WithMentions_RoundTripsTheSpans()
    {
        using SendChannelMessage req = new();
        ChannelMentionWire[] spans =
        [
            new ChannelMentionWire { ProviderUserId = "uid-1", Offset = 0, Length = 4 },
            new ChannelMentionWire { ProviderUserId = "uid-2", Offset = 5, Length = 4 },
        ];

        ChannelMessageSocketClient.PopulateSendChannelMessage(req, Guid.CreateVersion7(), Guid.CreateVersion7(), "@Lan @Nam hi", null, spans, null);

        using SendChannelMessage copy = SendChannelMessage.Deserialize(req.Serialize());
        Assert.Equal(2, copy.Mentions.Length);
        Assert.Equal(("uid-1", 0, 4), (copy.Mentions[0].ProviderUserId, copy.Mentions[0].Offset, copy.Mentions[0].Length));
        Assert.Equal(("uid-2", 5, 4), (copy.Mentions[1].ProviderUserId, copy.Mentions[1].Offset, copy.Mentions[1].Length));
    }

    [Fact]
    public void SendChannelMessage_WithNoMentions_SendsAnEmptyArray()
    {
        using SendChannelMessage req = new();

        ChannelMessageSocketClient.PopulateSendChannelMessage(req, Guid.CreateVersion7(), Guid.CreateVersion7(), "xin chào", null, [], null);

        using SendChannelMessage copy = SendChannelMessage.Deserialize(req.Serialize());
        Assert.Empty(copy.Mentions);
    }

    [Fact]
    public void SendChannelMessage_WithAQuote_SetsQuotedMessageId()
    {
        Guid quoted = Guid.CreateVersion7();
        using SendChannelMessage req = new();

        ChannelMessageSocketClient.PopulateSendChannelMessage(req, Guid.CreateVersion7(), Guid.CreateVersion7(), "dạ", null, [], quoted);

        using SendChannelMessage copy = SendChannelMessage.Deserialize(req.Serialize());
        Assert.Equal(quoted, copy.QuotedMessageId);
    }
}
