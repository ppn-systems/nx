// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Contacts;
using Nx.Contracts.Omnichannel.Contacts.C2S;
using Nx.Contracts.Omnichannel.Contacts.S2C;
using Nx.Socket.Omnichannel;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionChannelContactTests
{
    [Fact]
    public void GetContact_PopulatesAndMapsReply()
    {
        Assert.Equal(OmnichannelOpCode.GetContact, GetContact.StaticOpCode);
        Assert.Equal(OmnichannelOpCode.GetContactReply, GetContactReply.StaticOpCode);

        Guid id = Guid.CreateVersion7();
        using GetContact req = new();
        ChannelContactSocketClient.PopulateGetContact(req, id);
        using GetContact copy = GetContact.Deserialize(req.Serialize());
        Assert.Equal(id, copy.ContactId);

        Guid avatar = Guid.CreateVersion7();
        Guid conv = Guid.CreateVersion7();
        using GetContactReply reply = new()
        {
            Status = OpStatus.Ok,
            Contact = new ContactWire
            {
                ContactId = id,
                DisplayName = "Lan",
                Phone = "+84901234567",
                AvatarObjectId = avatar,
                ConversationIds = [conv],
                UpdatedAtUnixMs = 42,
            },
        };
        using GetContactReply rc = GetContactReply.Deserialize(reply.Serialize());
        ChannelContactSnapshot snap = ChannelContactSocketClient.CopyChannelContact(rc.Contact);
        Assert.Equal(id, snap.ContactId);
        Assert.Equal("Lan", snap.DisplayName);
        Assert.Equal("+84901234567", snap.Phone);
        Assert.Equal(avatar, snap.AvatarObjectId);
        Assert.Equal(conv, Assert.Single(snap.ConversationIds));
        Assert.Equal(42, snap.UpdatedAtUnixMs);

        ChannelContactSnapshot empty = ChannelContactSocketClient.CopyChannelContact(new ContactWire { ConversationIds = null! });
        Assert.Empty(empty.ConversationIds);
    }

    [Fact]
    public void UpdateContact_Populates()
    {
        Assert.Equal(OmnichannelOpCode.UpdateContact, UpdateContact.StaticOpCode);
        Guid id = Guid.CreateVersion7();
        using UpdateContact req = new();
        ChannelContactSocketClient.PopulateUpdateContact(req, id, "Lan", "0901234567");
        using UpdateContact copy = UpdateContact.Deserialize(req.Serialize());
        Assert.Equal(id, copy.ContactId);
        Assert.Equal("Lan", copy.DisplayName);
        Assert.Equal("0901234567", copy.Phone);

        using UpdateContact empty = new();
        ChannelContactSocketClient.PopulateUpdateContact(empty, id, null, null);
        Assert.Equal(string.Empty, empty.DisplayName);
        Assert.Equal(string.Empty, empty.Phone);
    }

    [Fact]
    public void ContactChangedEvent_MapsContact()
    {
        Guid id = Guid.CreateVersion7();
        using ContactChangedEvent ev = new() { Contact = new ContactWire { ContactId = id, DisplayName = "B", Phone = "1" } };
        using ContactChangedEvent copy = ContactChangedEvent.Deserialize(ev.Serialize());
        ChannelContactSnapshot snap = ChannelContactSocketClient.CopyChannelContact(copy.Contact);
        Assert.Equal(id, snap.ContactId);
        Assert.Equal("B", snap.DisplayName);
        Assert.Equal("1", snap.Phone);
    }

    [Fact]
    public void MergeContacts_Populates()
    {
        Assert.Equal((ushort)0x4058, MergeContacts.StaticOpCode);

        Guid target = Guid.CreateVersion7();
        Guid a = Guid.CreateVersion7();
        Guid b = Guid.CreateVersion7();
        using MergeContacts req = new();
        ChannelContactSocketClient.PopulateMergeContacts(req, target, [a, b]);
        using MergeContacts copy = MergeContacts.Deserialize(req.Serialize());
        Assert.Equal(target, copy.TargetContactId);
        Assert.Equal([a, b], copy.SourceContactIds);

        using MergeContacts none = new();
        ChannelContactSocketClient.PopulateMergeContacts(none, target, null);
        using MergeContacts noneCopy = MergeContacts.Deserialize(none.Serialize());
        Assert.Empty(noneCopy.SourceContactIds);
    }
}
