// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.C2S;
using Nx.Socket.Session;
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

        SocketSession.PopulateSendChannelMessage(req, conversation, client, string.Empty, attachment);

        using SendChannelMessage copy = SendChannelMessage.Deserialize(req.Serialize());
        Assert.Equal(conversation, copy.ConversationId);
        Assert.Equal(client, copy.ClientMessageId);
        Assert.Equal(attachment, copy.AttachmentObjectId);
    }

    [Fact]
    public void SendChannelMessage_WithoutAttachment_SendsEmptyGuid()
    {
        using SendChannelMessage req = new();

        SocketSession.PopulateSendChannelMessage(req, Guid.CreateVersion7(), Guid.CreateVersion7(), "xin chào", null);

        using SendChannelMessage copy = SendChannelMessage.Deserialize(req.Serialize());
        Assert.Equal(Guid.Empty, copy.AttachmentObjectId);
        Assert.Equal("xin chào", copy.Body);
    }
}
