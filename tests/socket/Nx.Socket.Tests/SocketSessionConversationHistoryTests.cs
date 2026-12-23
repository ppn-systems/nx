// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Socket.Omnichannel;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionConversationHistoryTests
{
    [Fact]
    public void Populate_SetsConversationIdBeforeSeqAndLimit()
    {
        Guid id = Guid.CreateVersion7();
        using LoadOlderConversationHistory req = new();

        ChannelMessageSocketClient.PopulateLoadOlderConversationHistory(req, id, 12, 50);

        using LoadOlderConversationHistory copy = LoadOlderConversationHistory.Deserialize(req.Serialize());
        Assert.Equal(id, copy.ConversationId);
        Assert.Equal(12, copy.BeforeSeq);
        Assert.Equal(50, copy.Limit);
    }

    [Fact]
    public void Populate_KeepsNegativeBeforeSeq()
    {
        using LoadOlderConversationHistory req = new();

        ChannelMessageSocketClient.PopulateLoadOlderConversationHistory(req, Guid.CreateVersion7(), -7, 20);

        using LoadOlderConversationHistory copy = LoadOlderConversationHistory.Deserialize(req.Serialize());
        Assert.Equal(-7, copy.BeforeSeq);
    }

    [Theory]
    [InlineData(ConversationHistoryLoadState.Messages)]
    [InlineData(ConversationHistoryLoadState.Fetching)]
    [InlineData(ConversationHistoryLoadState.Throttled)]
    [InlineData(ConversationHistoryLoadState.Unavailable)]
    public void Copy_MapsStateCommandIdAndStatus_ForEveryState(ConversationHistoryLoadState state)
    {
        Guid conversationId = Guid.CreateVersion7();
        Guid commandId = Guid.CreateVersion7();
        using LoadOlderConversationHistoryReply reply = new()
        {
            Status = OpStatus.Ok,
            ConversationId = conversationId,
            State = state,
            CommandId = commandId,
        };
        using LoadOlderConversationHistoryReply round = LoadOlderConversationHistoryReply.Deserialize(reply.Serialize());

        ConversationHistoryOutcome outcome = ChannelMessageSocketClient.CopyConversationHistory(round);

        Assert.True(outcome.IsOk);
        Assert.Equal(conversationId, outcome.ConversationId);
        Assert.Equal(state, outcome.State);
        Assert.Equal(commandId, outcome.CommandId);
        Assert.Empty(outcome.Messages);
    }

    [Fact]
    public void Copy_KeepsNegativeSeqOfEveryMessageAndTheirOrder()
    {
        using LoadOlderConversationHistoryReply reply = new()
        {
            Status = OpStatus.Ok,
            State = ConversationHistoryLoadState.Messages,
            Messages =
            [
                new ChannelMessageWire { MessageId = Guid.CreateVersion7(), Seq = -2, Body = "a" },
                new ChannelMessageWire { MessageId = Guid.CreateVersion7(), Seq = -1, Body = "b" },
            ],
        };
        using LoadOlderConversationHistoryReply round = LoadOlderConversationHistoryReply.Deserialize(reply.Serialize());

        ConversationHistoryOutcome outcome = ChannelMessageSocketClient.CopyConversationHistory(round);

        Assert.Equal([-2L, -1L], outcome.Messages.Select(m => m.Seq));
    }

    [Fact]
    public void Copy_KeepsTheFailureReason()
    {
        using LoadOlderConversationHistoryReply reply = new()
        {
            Status = OpStatus.Ok,
            State = ConversationHistoryLoadState.Messages,
            Messages = [new ChannelMessageWire { MessageId = Guid.CreateVersion7(), Seq = 1, DeliveryState = DeliveryState.Failed, FailureReason = DeliveryFailureReason.OutcomeUnknown }],
        };
        using LoadOlderConversationHistoryReply round = LoadOlderConversationHistoryReply.Deserialize(reply.Serialize());

        ConversationHistoryOutcome outcome = ChannelMessageSocketClient.CopyConversationHistory(round);

        Assert.Equal(DeliveryFailureReason.OutcomeUnknown, Assert.Single(outcome.Messages).FailureReason);
    }

    [Fact]
    public void Copy_NullMessages_BecomeEmpty()
    {
        using LoadOlderConversationHistoryReply reply = new() { Status = OpStatus.Ok, Messages = null! };

        Assert.Empty(ChannelMessageSocketClient.CopyConversationHistory(reply).Messages);
    }

    [Theory]
    [InlineData(ConversationHistoryFetchOutcome.Loaded)]
    [InlineData(ConversationHistoryFetchOutcome.Exhausted)]
    [InlineData(ConversationHistoryFetchOutcome.Throttled)]
    [InlineData(ConversationHistoryFetchOutcome.Failed)]
    public void CopyFinished_MapsCommandIdAndEveryOutcome(ConversationHistoryFetchOutcome outcome)
    {
        Guid commandId = Guid.CreateVersion7();
        using ConversationHistoryFetchFinishedEvent pkt = new() { CommandId = commandId, Outcome = outcome };
        using ConversationHistoryFetchFinishedEvent round = ConversationHistoryFetchFinishedEvent.Deserialize(pkt.Serialize());

        ConversationHistoryFetchFinishedSnapshot snapshot = ChannelMessageSocketClient.CopyConversationHistoryFetchFinished(round);

        Assert.Equal(new ConversationHistoryFetchFinishedSnapshot(commandId, outcome), snapshot);
    }
}
