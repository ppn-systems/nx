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

public sealed class SocketSessionInboxTests
{
    [Fact]
    public void List_Populate_RoundTrips_AndWritesEveryFieldOfAPooledRequest()
    {
        Guid member = Guid.CreateVersion7();
        Guid tag = Guid.CreateVersion7();
        Guid account = Guid.CreateVersion7();
        Guid stage = Guid.CreateVersion7();
        Guid after = Guid.CreateVersion7();
        using ListInboxConversations req = new();
        ConversationSocketClient.PopulateListInbox(
            req,
            new InboxListQuery
            {
                NotAnswered = true,
                Unread = true,
                Phone = InboxPhoneFilter.WithoutPhone,
                AssigneeMemberId = member,
                Unassigned = true,
                TagIds = [tag],
                ChannelAccountIds = [account],
                LastMessageFromUnixMs = 5,
                LastMessageToUnixMs = 9,
                StageId = stage,
                Limit = 20,
            },
            new InboxPageKey(after, -77));

        using ListInboxConversations copy = ListInboxConversations.Deserialize(req.Serialize());

        Assert.Equal(
            (true, true, InboxPhoneFilter.WithoutPhone, member, true, 5L, 9L, stage, after, -77L, 20),
            (copy.NotAnswered, copy.Unread, copy.Phone, copy.AssigneeMemberId, copy.Unassigned, copy.LastMessageFromUnixMs, copy.LastMessageToUnixMs, copy.StageId, copy.AfterConversationId, copy.AfterPosition, copy.Limit));
        Assert.Equal([tag], copy.TagIds);
        Assert.Equal([account], copy.ChannelAccountIds);

        ConversationSocketClient.PopulateListInbox(req, new InboxListQuery(), null);

        Assert.Equal(
            (false, false, InboxPhoneFilter.Any, Guid.Empty, false, 0L, 0L, Guid.Empty, Guid.Empty, 0L, 0),
            (req.NotAnswered, req.Unread, req.Phone, req.AssigneeMemberId, req.Unassigned, req.LastMessageFromUnixMs, req.LastMessageToUnixMs, req.StageId, req.AfterConversationId, req.AfterPosition, req.Limit));
        Assert.Empty(req.TagIds);
        Assert.Empty(req.ChannelAccountIds);
    }

    [Fact]
    public void Reply_Copy_CarriesTheRowsAndWhereTheNextPageStarts()
    {
        Guid conversation = Guid.CreateVersion7();
        Guid next = Guid.CreateVersion7();
        using ListInboxConversationsReply reply = new()
        {
            Status = OpStatus.Ok,
            Conversations = [new ConversationWire { ConversationId = conversation }],
            NextConversationId = next,
            NextPosition = -5,
        };
        using ListInboxConversationsReply roundTripped = ListInboxConversationsReply.Deserialize(reply.Serialize());

        InboxListOutcome outcome = ConversationSocketClient.CopyInbox(roundTripped);

        Assert.Equal((OpStatus.Ok, new InboxPageKey(next, -5)), (outcome.Status, outcome.Next));
        Assert.Equal(conversation, Assert.Single(outcome.Conversations).ConversationId);

        reply.NextConversationId = Guid.Empty;

        Assert.Null(ConversationSocketClient.CopyInbox(reply).Next);
    }

    [Fact]
    public void Counts_Copy_CarriesEveryCount()
    {
        using GetInboxCountsReply reply = new() { Status = OpStatus.Ok, NotAnswered = 3, Unread = 2, Unassigned = 1 };
        using GetInboxCountsReply roundTripped = GetInboxCountsReply.Deserialize(reply.Serialize());

        Assert.Equal(new InboxCountsOutcome(OpStatus.Ok, 3, 2, 1), ConversationSocketClient.CopyInboxCounts(roundTripped));
    }

    [Fact]
    public void ARequestOverABound_IsMalformed()
    {
        using ListInboxConversations tags = new() { TagIds = new Guid[ListInboxConversations.MaxTagIds + 1] };
        using ListInboxConversations accounts = new() { ChannelAccountIds = new Guid[ListInboxConversations.MaxChannelAccountIds + 1] };
        using ListInboxConversations full = new() { TagIds = new Guid[10], ChannelAccountIds = new Guid[20] };
        using GetInboxCounts counts = new() { ChannelAccountIds = new Guid[GetInboxCounts.MaxChannelAccountIds + 1] };

        Assert.False(tags.Validate(out _));
        Assert.False(accounts.Validate(out _));
        Assert.True(full.Validate(out _));
        Assert.False(counts.Validate(out _));
    }
}
