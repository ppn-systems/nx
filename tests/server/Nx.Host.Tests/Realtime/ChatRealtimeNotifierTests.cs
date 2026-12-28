// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Abstractions.Persistence.Chat;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Chat.Contacts.S2C;
using Nx.Contracts.Chat.Labels.S2C;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Messages.S2C;
using Nx.Contracts.Chat.Polls.S2C;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Chat.Rooms.S2C;
using Nx.Domain.Identifiers;
using Nx.Handlers.Realtime;
using Xunit;

namespace Nx.Host.Tests.Realtime;

public sealed class ChatRealtimeNotifierTests
{
    private readonly RealtimeTestKit _kit = new();

    private ChatRealtimeNotifier Create() => new(_kit.Hub, _kit.Broadcaster, _kit.Groups, _kit.Registry);

    [Fact]
    public async Task PublishRoomMessageCreated_MulticastsToRoomGroupOfThatOrganizationOnly()
    {
        OrganizationId organizationA = RealtimeIds.NewOrganization();
        OrganizationId organizationB = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        RoomId room = RoomId.NewVersion7();
        TestConnection inA = _kit.Connect(organizationA, member);
        TestConnection inB = _kit.Connect(organizationB, member);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Room(organizationA, room), inA.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Room(organizationB, RoomId.NewVersion7()), inB.Connection, CancellationToken.None);
        await using ChatRealtimeNotifier notifier = this.Create();

        await notifier.PublishRoomMessageCreatedAsync(organizationA, RealtimeHelpers.Message(organizationA, room, 1), null, CancellationToken.None);

        Multicast sent = Assert.Single(_kit.Broadcaster.Multicasts);
        Assert.Equal(RealtimeIds.Room(organizationA, room), sent.Group);
        Assert.Equal(RoomTimelineEvent.StaticOpCode, sent.OpCode);
        _ = Assert.Single(inA.Received);
        Assert.Empty(inB.Received);
    }

    [Fact]
    public async Task PublishRoomMessageCreated_ExcludedConnection_UsesMulticastExcept()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        RoomId room = RoomId.NewVersion7();
        TestConnection sender = _kit.Connect(organization, RealtimeIds.NewMember());
        TestConnection peer = _kit.Connect(organization, RealtimeIds.NewMember());
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Room(organization, room), sender.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Room(organization, room), peer.Connection, CancellationToken.None);
        await using ChatRealtimeNotifier notifier = this.Create();

        await notifier.PublishRoomMessageCreatedAsync(organization, RealtimeHelpers.Message(organization, room, 1), sender.Id, CancellationToken.None);

        Assert.True(Assert.Single(_kit.Broadcaster.Multicasts).Except);
        Assert.Empty(sender.Received);
        _ = Assert.Single(peer.Received);
    }

    [Fact]
    public async Task QuotedWriter_IsSaidOnlyByTheAnnouncementOfANewMessage()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        RoomId room = RoomId.NewVersion7();
        MemberId quoted = RealtimeIds.NewMember();
        TestConnection reader = _kit.Connect(organization, RealtimeIds.NewMember());
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Room(organization, room), reader.Connection, CancellationToken.None);
        await using ChatRealtimeNotifier notifier = this.Create();
        Nx.Domain.Chat.MessageRecord reply = RealtimeHelpers.Message(organization, room, 3) with { QuotedSenderId = quoted };

        await notifier.PublishRoomMessageCreatedAsync(organization, reply, null, CancellationToken.None);
        await notifier.PublishRoomMessageChangedAsync(organization, reply with { ModSeq = 4 }, MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageEdited, null, CancellationToken.None);
        await notifier.PublishRoomMessageCreatedAsync(organization, RealtimeHelpers.Message(organization, room, 5), null, CancellationToken.None);

        Assert.Equal(
            [quoted.Value, Guid.Empty, Guid.Empty],
            reader.Received.Select(p => RoomTimelineEvent.Deserialize(p.Bytes).QuotedSenderMemberId));
    }

    [Fact]
    public async Task PublishRoomMessageChangedAsync_UsesGivenKindAndMessageModSeq()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        RoomId room = RoomId.NewVersion7();
        TestConnection reader = _kit.Connect(organization, RealtimeIds.NewMember());
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Room(organization, room), reader.Connection, CancellationToken.None);
        await using ChatRealtimeNotifier notifier = this.Create();
        Nx.Domain.Chat.MessageRecord record = RealtimeHelpers.Message(organization, room, 3) with { ModSeq = 9, Body = "edited text" };

        await notifier.PublishRoomMessageChangedAsync(organization, record, MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageEdited, null, CancellationToken.None);

        RoomTimelineEvent captured = RoomTimelineEvent.Deserialize(Assert.Single(reader.Received).Bytes);
        Assert.Equal(RoomTimelineEventKind.MessageEdited, captured.Kind);
        Assert.Equal(record.ModSeq, captured.Message.ModSeq);
        Assert.Equal(3L, captured.RoomSeq);
        Assert.Equal("edited text", captured.Message.Body);
    }

    [Fact]
    public async Task PublishRoomMessageChangedAsync_RecalledSnapshot_PushBytesNeverContainOriginalText()
    {
        const string Original = "the-original-secret-body";
        OrganizationId organization = RealtimeIds.NewOrganization();
        RoomId room = RoomId.NewVersion7();
        TestConnection reader = _kit.Connect(organization, RealtimeIds.NewMember());
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Room(organization, room), reader.Connection, CancellationToken.None);
        await using ChatRealtimeNotifier notifier = this.Create();
        // The committed recalled row has no body; even a row that still held text must be blanked by the wire mapper.
        Nx.Domain.Chat.MessageRecord record = RealtimeHelpers.Message(organization, room, 3) with { ModSeq = 4, Body = Original, RecalledAt = DateTimeOffset.UtcNow };

        await notifier.PublishRoomMessageChangedAsync(organization, record, MessageHiddenMembers.Nobody, RoomTimelineEventKind.MessageRecalled, null, CancellationToken.None);

        byte[] bytes = Assert.Single(reader.Received).Bytes;
        Assert.False(bytes.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes(Original)) >= 0);
        RoomTimelineEvent captured = RoomTimelineEvent.Deserialize(bytes);
        Assert.Equal(RoomTimelineEventKind.MessageRecalled, captured.Kind);
        Assert.True(captured.Message.IsRecalled);
        Assert.Equal(string.Empty, captured.Message.Body);
    }

    [Fact]
    public async Task PublishRoomMessageCreated_SameRoom_DeliversInEnqueueOrder()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        RoomId room = RoomId.NewVersion7();
        TestConnection reader = _kit.Connect(organization, RealtimeIds.NewMember());
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Room(organization, room), reader.Connection, CancellationToken.None);
        await using ChatRealtimeNotifier notifier = this.Create();

        List<Task> pending = [];
        for (int seq = 1; seq <= 20; seq++)
        {
            pending.Add(notifier.PublishRoomMessageCreatedAsync(organization, RealtimeHelpers.Message(organization, room, seq), null, CancellationToken.None));
        }

        await Task.WhenAll(pending);

        long[] delivered = [.. reader.Received.Select(p => RoomTimelineEvent.Deserialize(p.Bytes).RoomSeq)];
        Assert.Equal(Enumerable.Range(1, 20).Select(i => (long)i), delivered);
    }

    [Fact]
    public async Task PublishRoomListChanged_TargetsMemberGroupOfThatOrganization()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        OrganizationId otherOrganization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection own = _kit.Connect(organization, member);
        TestConnection foreign = _kit.Connect(otherOrganization, member);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Member(organization, member), own.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Member(otherOrganization, member), foreign.Connection, CancellationToken.None);
        await using ChatRealtimeNotifier notifier = this.Create();

        await notifier.PublishRoomListChangedAsync(organization, member, RoomId.NewVersion7(), RoomListChangeKind.Joined, 0, 0, 0, CancellationToken.None);

        Assert.Equal(RealtimeIds.Member(organization, member), Assert.Single(_kit.Broadcaster.Multicasts).Group);
        Assert.Equal([RoomListChangedEvent.StaticOpCode], own.OpCodes);
        Assert.Empty(foreign.Received);
    }

    [Fact]
    public async Task PublishContactsChanged_TargetsMemberGroupOfThatOrganization()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        OrganizationId otherOrganization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection own = _kit.Connect(organization, member);
        TestConnection foreign = _kit.Connect(otherOrganization, member);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Member(organization, member), own.Connection, CancellationToken.None);
        await _kit.Groups.AddToGroupAsync(RealtimeIds.Member(otherOrganization, member), foreign.Connection, CancellationToken.None);
        await using ChatRealtimeNotifier notifier = this.Create();

        await notifier.PublishContactsChangedAsync(organization, member, ContactsChangeKind.FriendRequestReceived, Guid.NewGuid(), CancellationToken.None);

        Assert.Equal(RealtimeIds.Member(organization, member), Assert.Single(_kit.Broadcaster.Multicasts).Group);
        Assert.Equal([ContactsChangedEvent.StaticOpCode], own.OpCodes);
        Assert.Empty(foreign.Received);
    }

    [Fact]
    public async Task PublishConversationLabelsChanged_SendsToEveryConnectionOfTheMemberExceptTheExcludedOne()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        OrganizationId otherOrganization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        TestConnection first = _kit.Connect(organization, member);
        TestConnection second = _kit.Connect(organization, member);
        TestConnection foreign = _kit.Connect(otherOrganization, member);
        await using ChatRealtimeNotifier notifier = this.Create();

        await notifier.PublishConversationLabelsChangedAsync(organization, member, [], first.Id, CancellationToken.None);

        Assert.Empty(first.Received);
        Assert.Equal([ConversationLabelsChangedEvent.StaticOpCode], second.OpCodes);
        Assert.Empty(foreign.Received);
        Assert.Empty(_kit.Broadcaster.Multicasts);
    }

    [Fact]
    public async Task PublishRoomHistoryHidden_SaysSoToTheMembersOtherConnectionsOnly()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        RoomId room = RoomId.NewVersion7();
        TestConnection first = _kit.Connect(organization, member);
        TestConnection second = _kit.Connect(organization, member);
        TestConnection foreign = _kit.Connect(RealtimeIds.NewOrganization(), member);
        await using ChatRealtimeNotifier notifier = this.Create();

        await notifier.PublishRoomHistoryHiddenAsync(organization, member, room, first.Id, CancellationToken.None);

        Assert.Empty(first.Received);
        RoomListChangedEvent sent = RoomListChangedEvent.Deserialize(Assert.Single(second.Received).Bytes);
        Assert.Equal((room.Value, RoomListChangeKind.HistoryHidden), (sent.RoomId, sent.ChangeKind));
        Assert.Empty(foreign.Received);
    }

    [Fact]
    public async Task PublishOwnPollVote_SendsTheVoteToTheMembersOtherConnectionsOnly()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        RoomId room = RoomId.NewVersion7();
        MessageId message = MessageId.NewVersion7();
        TestConnection voting = _kit.Connect(organization, member);
        TestConnection other = _kit.Connect(organization, member);
        TestConnection foreign = _kit.Connect(RealtimeIds.NewOrganization(), member);
        await using ChatRealtimeNotifier notifier = this.Create();
        Nx.Domain.Chat.PollRecord poll = new() { Options = ["a", "b"], Counts = [0, 1], VoterCount = 1 };

        await notifier.PublishOwnPollVoteAsync(organization, member, room, message, poll, voting.Id, CancellationToken.None);

        Assert.Empty(voting.Received);
        PollChangedEvent sent = PollChangedEvent.Deserialize(Assert.Single(other.Received).Bytes);
        Assert.Equal((room.Value, message.Value), (sent.RoomId, sent.MessageId));
        Assert.Equal([0, 1], Assert.Single(sent.Polls).Counts);
        Assert.Empty(foreign.Received);
    }

    [Fact]
    public async Task PublishRoomListChanged_BroadcasterThrows_IsSwallowed()
    {
        OrganizationId organization = RealtimeIds.NewOrganization();
        MemberId member = RealtimeIds.NewMember();
        _kit.Broadcaster.ThrowOnMulticast = true;
        await using ChatRealtimeNotifier notifier = this.Create();

        await notifier.PublishRoomListChangedAsync(organization, member, RoomId.NewVersion7(), RoomListChangeKind.Joined, 0, 0, 0, CancellationToken.None);

        Assert.Empty(_kit.Broadcaster.Multicasts);
    }
}
