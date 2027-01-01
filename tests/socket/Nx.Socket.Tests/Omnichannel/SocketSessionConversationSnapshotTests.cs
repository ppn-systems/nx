// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Messages.S2C;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Messages;
using Xunit;

namespace Nx.Socket.Tests.Omnichannel;

public sealed class SocketSessionConversationSnapshotTests
{
    [Fact]
    public void CopyConversation_CarriesMarkers()
    {
        ConversationSnapshot snapshot = ConversationSocketClient.CopyConversation(new ConversationWire
        {
            ConversationId = Guid.CreateVersion7(),
            Pinned = true,
            MutedUntilUnixMs = -1,
            ManualUnread = true,
        });

        Assert.True(snapshot.Pinned);
        Assert.Equal(-1L, snapshot.MutedUntilUnixMs);
        Assert.True(snapshot.ManualUnread);
    }

    [Fact]
    public void CopyConversation_CarriesTheReplyDeadline()
    {
        ConversationSnapshot snapshot = ConversationSocketClient.CopyConversation(new ConversationWire { ReplyDeadlineAtUnixMs = 1_800_000_000_123 });

        Assert.Equal(1_800_000_000_123L, snapshot.ReplyDeadlineAtUnixMs);
    }

    [Fact]
    public void CopySendOutcome_CarriesTheClosedReplyWindow()
    {
        using SendChannelMessageReply reply = new() { Status = OpStatus.Conflict, ReplyWindowClosed = true };

        SendChannelMessageOutcome outcome = ChannelMessageSocketClient.CopySendOutcome(reply);

        Assert.Equal(OpStatus.Conflict, outcome.Status);
        Assert.True(outcome.ReplyWindowClosed);
    }

    [Fact]
    public void CopyConversation_DefaultWire_HasNoMarkers()
    {
        ConversationSnapshot snapshot = ConversationSocketClient.CopyConversation(new ConversationWire { ConversationId = Guid.CreateVersion7() });

        Assert.False(snapshot.Pinned);
        Assert.Equal(0L, snapshot.MutedUntilUnixMs);
        Assert.False(snapshot.ManualUnread);
    }
}
