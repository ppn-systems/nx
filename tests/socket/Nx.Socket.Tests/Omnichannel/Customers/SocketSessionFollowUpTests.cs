// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Contracts.Omnichannel.FollowUps.C2S;
using Nx.Contracts.Omnichannel.FollowUps.S2C;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Customers;
using Xunit;

namespace Nx.Socket.Tests.Omnichannel.Customers;

public sealed class SocketSessionFollowUpTests
{
    [Fact]
    public void GetAndCancel_Populate_RoundTrips()
    {
        Guid contact = Guid.CreateVersion7();
        Guid followUp = Guid.CreateVersion7();
        using GetFollowUps get = new();
        FollowUpSocketClient.PopulateGet(get, contact);
        using CancelFollowUp cancel = new();
        FollowUpSocketClient.PopulateCancel(cancel, followUp, 7);

        using GetFollowUps getCopy = GetFollowUps.Deserialize(get.Serialize());
        using CancelFollowUp cancelCopy = CancelFollowUp.Deserialize(cancel.Serialize());

        Assert.Equal(contact, getCopy.ContactId);
        Assert.Equal((followUp, 7), (cancelCopy.FollowUpId, cancelCopy.Version));
    }

    [Fact]
    public void Set_Populate_RoundTrips()
    {
        Guid conversation = Guid.CreateVersion7();
        Guid member = Guid.CreateVersion7();
        using SetFollowUp req = new();
        FollowUpSocketClient.PopulateSet(req, conversation, new FollowUpDraft(FollowUpKind.Meet, "gặp phụ huynh", 1_800_000_000_123, member));

        using SetFollowUp copy = SetFollowUp.Deserialize(req.Serialize());

        Assert.Equal(
            (conversation, FollowUpKind.Meet, "gặp phụ huynh", 1_800_000_000_123L, member),
            (copy.ConversationId, copy.Kind, copy.Note, copy.DueAtUnixMs, copy.MemberId));
    }

    [Fact]
    public void SetForContact_Populate_RoundTrips()
    {
        Guid contact = Guid.CreateVersion7();
        Guid member = Guid.CreateVersion7();
        using SetContactFollowUp req = new();
        FollowUpSocketClient.PopulateSetForContact(req, contact, new FollowUpDraft(FollowUpKind.Meet, "gặp phụ huynh", 1_800_000_000_123, member));

        using SetContactFollowUp copy = SetContactFollowUp.Deserialize(req.Serialize());

        Assert.Equal(
            (contact, FollowUpKind.Meet, "gặp phụ huynh", 1_800_000_000_123L, member),
            (copy.ContactId, copy.Kind, copy.Note, copy.DueAtUnixMs, copy.MemberId));
    }

    [Fact]
    public void Finish_Populate_CarriesTheNextOne_OrNoDueTime()
    {
        Guid followUp = Guid.CreateVersion7();
        Guid member = Guid.CreateVersion7();
        using FinishFollowUp with = new();
        FollowUpSocketClient.PopulateFinish(with, followUp, 3, new FollowUpDraft(FollowUpKind.Message, "nhắn", 1_800_000_000_123, member));
        using FinishFollowUp without = new();
        FollowUpSocketClient.PopulateFinish(without, followUp, 3, null);

        using FinishFollowUp withCopy = FinishFollowUp.Deserialize(with.Serialize());
        using FinishFollowUp withoutCopy = FinishFollowUp.Deserialize(without.Serialize());

        Assert.Equal(
            (followUp, 3, FollowUpKind.Message, "nhắn", 1_800_000_000_123L, member),
            (withCopy.FollowUpId, withCopy.Version, withCopy.NextKind, withCopy.NextNote, withCopy.NextDueAtUnixMs, withCopy.NextMemberId));
        Assert.Equal((followUp, 3, 0L, Guid.Empty), (withoutCopy.FollowUpId, withoutCopy.Version, withoutCopy.NextDueAtUnixMs, withoutCopy.NextMemberId));
    }

    [Fact]
    public void Replies_Copy_EveryField_AndAnEmptyWireAsNone()
    {
        FollowUpWire wire = Wire(done: true);
        FollowUpWire open = Wire(done: false);
        using GetFollowUpsReply reply = new() { Status = OpStatus.Ok, Open = open, Finished = [wire, new FollowUpWire()] };
        using GetFollowUpsReply roundTripped = GetFollowUpsReply.Deserialize(reply.Serialize());
        using GetFollowUpsReply none = new() { Status = OpStatus.NotFound };

        GetFollowUpsOutcome outcome = FollowUpSocketClient.CopyOutcome(roundTripped);
        GetFollowUpsOutcome empty = FollowUpSocketClient.CopyOutcome(none);

        Assert.Equal(OpStatus.Ok, outcome.Status);
        Assert.Equal(Snapshot(open), outcome.Open);
        Assert.Equal(Snapshot(wire), Assert.Single(outcome.Finished));
        Assert.Equal((OpStatus.NotFound, default(FollowUpSnapshot), 0), (empty.Status, empty.Open, empty.Finished.Count));
    }

    [Fact]
    public void ChangedEvent_Copy_CarriesTheContactAndTheOpenOne()
    {
        Guid contact = Guid.CreateVersion7();
        FollowUpWire open = Wire(done: false);
        using FollowUpChangedEvent changed = new() { ContactId = contact, Open = open };
        using FollowUpChangedEvent closed = new() { ContactId = contact, Open = new FollowUpWire() };

        using FollowUpChangedEvent roundTripped = FollowUpChangedEvent.Deserialize(changed.Serialize());

        Assert.Equal(new FollowUpChange(contact, Snapshot(open)), FollowUpSocketClient.CopyChange(roundTripped));
        Assert.Equal(new FollowUpChange(contact, null), FollowUpSocketClient.CopyChange(closed));
    }

    [Fact]
    public void Conversation_Copy_CarriesTheFollowUpDueTime()
    {
        ConversationSnapshot snapshot = ConversationSocketClient.CopyConversation(new ConversationWire { FollowUpDueAtUnixMs = 1_800_000_000_123 });

        Assert.Equal(1_800_000_000_123, snapshot.FollowUpDueAtUnixMs);
    }

    private static FollowUpWire Wire(bool done)
        => new()
        {
            FollowUpId = Guid.CreateVersion7(),
            ContactId = Guid.CreateVersion7(),
            ConversationId = Guid.CreateVersion7(),
            Kind = FollowUpKind.Call,
            Note = "gọi lại",
            DueAtUnixMs = 1_800_000_000_001,
            MemberId = Guid.CreateVersion7(),
            CreatedByMemberId = Guid.CreateVersion7(),
            CreatedAtUnixMs = 1_800_000_000_002,
            Version = 4,
            DoneAtUnixMs = done ? 1_800_000_000_003 : 0,
            DoneByMemberId = done ? Guid.CreateVersion7() : Guid.Empty,
        };

    private static FollowUpSnapshot Snapshot(FollowUpWire w)
        => new(w.FollowUpId, w.ContactId, w.ConversationId, w.Kind, w.Note, w.DueAtUnixMs, w.MemberId, w.CreatedByMemberId, w.CreatedAtUnixMs, w.Version, w.DoneAtUnixMs, w.DoneByMemberId);
}
