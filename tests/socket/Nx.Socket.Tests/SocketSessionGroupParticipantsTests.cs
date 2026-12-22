// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Conversations.C2S;
using Nx.Contracts.Omnichannel.Conversations.S2C;
using Nx.Socket.Omnichannel;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionGroupParticipantsTests
{
    [Fact]
    public void Populate_SetsConversationId()
    {
        Guid id = Guid.CreateVersion7();
        using GetGroupParticipants req = new();

        GroupParticipantSocketClient.PopulateGetGroupParticipants(req, id);

        using GetGroupParticipants copy = GetGroupParticipants.Deserialize(req.Serialize());
        Assert.Equal(id, copy.ConversationId);
    }

    [Fact]
    public void Copy_MapsEveryReplyField()
    {
        Guid id = Guid.CreateVersion7();
        using GetGroupParticipantsReply reply = new()
        {
            Status = OpStatus.Ok,
            ConversationId = id,
            GroupMemberCount = 42,
            Truncated = true,
            Participants =
            [
                new GroupParticipantWire { ProviderUserId = "uid-1", DisplayName = "Lan", LastMessageAtUnixMs = 1_000 },
                new GroupParticipantWire { ProviderUserId = "uid-2", DisplayName = "Minh", LastMessageAtUnixMs = 2_000 },
            ],
        };
        using GetGroupParticipantsReply round = GetGroupParticipantsReply.Deserialize(reply.Serialize());

        GroupParticipantsOutcome outcome = GroupParticipantSocketClient.CopyGroupParticipants(round);

        Assert.True(outcome.IsOk);
        Assert.Equal(id, outcome.ConversationId);
        Assert.Equal(42, outcome.GroupMemberCount);
        Assert.True(outcome.Truncated);
        Assert.Equal(2, outcome.Participants.Count);
        Assert.Equal(new GroupParticipantSnapshot("uid-1", "Lan", 1_000), outcome.Participants[0]);
        Assert.Equal(new GroupParticipantSnapshot("uid-2", "Minh", 2_000), outcome.Participants[1]);
    }

    [Fact]
    public void Copy_NullParticipantsAndNullNames_BecomeEmptyValues()
    {
        using GetGroupParticipantsReply none = new() { Status = OpStatus.Ok, Participants = null! };
        using GetGroupParticipantsReply nulls = new()
        {
            Status = OpStatus.Ok,
            Participants = [new GroupParticipantWire { ProviderUserId = null!, DisplayName = null!, LastMessageAtUnixMs = 5 }],
        };

        Assert.Empty(GroupParticipantSocketClient.CopyGroupParticipants(none).Participants);
        GroupParticipantSnapshot item = Assert.Single(GroupParticipantSocketClient.CopyGroupParticipants(nulls).Participants);
        Assert.Equal(string.Empty, item.ProviderUserId);
        Assert.Equal(string.Empty, item.DisplayName);
        Assert.Equal(5, item.LastMessageAtUnixMs);
    }

    [Fact]
    public void Copy_NonOkStatus_IsPassedThroughWithNoParticipants()
    {
        using GetGroupParticipantsReply reply = new() { Status = OpStatus.NotFound, ConversationId = Guid.CreateVersion7() };

        GroupParticipantsOutcome outcome = GroupParticipantSocketClient.CopyGroupParticipants(reply);

        Assert.False(outcome.IsOk);
        Assert.Equal(OpStatus.NotFound, outcome.Status);
        Assert.Empty(outcome.Participants);
    }
}
