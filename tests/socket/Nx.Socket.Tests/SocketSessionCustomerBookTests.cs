// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Customers.C2S;
using Nx.Contracts.Omnichannel.Customers.S2C;
using Nx.Socket.Omnichannel;
using Xunit;

namespace Nx.Socket.Tests;

public sealed class SocketSessionCustomerBookTests
{
    [Fact]
    public void List_Populate_RoundTrips_AndWritesEveryFieldOfAPooledRequest()
    {
        Guid stage = Guid.CreateVersion7();
        Guid tag = Guid.CreateVersion7();
        Guid member = Guid.CreateVersion7();
        Guid account = Guid.CreateVersion7();
        Guid contact = Guid.CreateVersion7();
        using ListCustomerBook req = new();
        CustomerBookClient.PopulateList(
            req,
            new CustomerBookFilter("an", stage, [tag], member, true, InboxPhoneFilter.WithoutPhone, [account], CustomerBoughtFilter.NotBought, 5, 9, CustomerBookOrder.Name, true, 20),
            new CustomerBookPageKey(contact, 77, "an"));

        using ListCustomerBook copy = ListCustomerBook.Deserialize(req.Serialize());

        Assert.Equal(
            ("an", stage, member, true, InboxPhoneFilter.WithoutPhone, CustomerBoughtFilter.NotBought, 5L, 9L, CustomerBookOrder.Name, true, contact, 77L, 20),
            (copy.Text, copy.StageId, copy.AssigneeMemberId, copy.Unassigned, copy.Phone, copy.Bought, copy.AddedFromUnixMs, copy.AddedToUnixMs, copy.Order, copy.Ascending, copy.AfterContactId, copy.AfterPosition, copy.Limit));
        Assert.Equal([tag], copy.TagIds);
        Assert.Equal([account], copy.ChannelAccountIds);
        Assert.Equal("an", copy.AfterName);

        CustomerBookClient.PopulateList(req, new CustomerBookFilter(), null);

        Assert.Equal(
            (string.Empty, Guid.Empty, Guid.Empty, false, InboxPhoneFilter.Any, CustomerBoughtFilter.Any, 0L, 0L, CustomerBookOrder.LastMessage, false, Guid.Empty, 0L, 0),
            (req.Text, req.StageId, req.AssigneeMemberId, req.Unassigned, req.Phone, req.Bought, req.AddedFromUnixMs, req.AddedToUnixMs, req.Order, req.Ascending, req.AfterContactId, req.AfterPosition, req.Limit));
        Assert.Empty(req.TagIds);
        Assert.Empty(req.ChannelAccountIds);
        Assert.Empty(req.AfterName);
    }

    [Fact]
    public void Create_AndDetails_Populate_RoundTrip()
    {
        using CreateCustomer create = new();
        CustomerBookClient.PopulateCreate(create, new NewCustomerDraft("Khách", "0901234567", 3, 4, 2000, "a@b.vn", MemberGender.Male));
        using CreateCustomer created = CreateCustomer.Deserialize(create.Serialize());

        Assert.Equal(
            ("Khách", "0901234567", (byte)3, (byte)4, (short)2000, "a@b.vn", MemberGender.Male),
            (created.DisplayName, created.PhoneNumber, created.BirthDay, created.BirthMonth, created.BirthYear, created.Email, created.Gender));

        Guid contact = Guid.CreateVersion7();
        using SetCustomerDetails set = new();
        CustomerBookClient.PopulateDetails(set, contact, new CustomerDetailsSnapshot(6, 5, 7, 1990, "c@d.vn", MemberGender.Female));
        using SetCustomerDetails written = SetCustomerDetails.Deserialize(set.Serialize());

        Assert.Equal(
            (contact, 6L, (byte)5, (byte)7, (short)1990, "c@d.vn", MemberGender.Female),
            (written.ContactId, written.Version, written.BirthDay, written.BirthMonth, written.BirthYear, written.Email, written.Gender));
    }

    [Fact]
    public void Reply_Copy_CarriesEveryField_AndAsksTheNextPageAfterTheLastRow()
    {
        CustomerBookRowWire full = new()
        {
            ContactId = Guid.CreateVersion7(),
            DisplayName = "Phụ huynh",
            MaskedPhone = "•••567",
            ChannelKinds = [ChannelKind.FacebookPage],
            StageId = Guid.CreateVersion7(),
            TagIds = [Guid.CreateVersion7()],
            AssigneeMemberIds = [Guid.CreateVersion7()],
            TimesBought = 3,
            LastPurchaseAtUnixMs = 4,
            LastMessageAtUnixMs = 5,
            AddedAtUnixMs = 6,
            ConversationId = Guid.CreateVersion7(),
        };
        using ListCustomerBookReply reply = new() { Status = OpStatus.Ok, Customers = [full], HasMore = true, NextPosition = 42, Total = 7, TotalIsMore = true, NextName = "phu huynh" };
        using ListCustomerBookReply roundTripped = ListCustomerBookReply.Deserialize(reply.Serialize());

        CustomerBookOutcome outcome = CustomerBookClient.CopyList(roundTripped);

        Assert.Equal((OpStatus.Ok, 7, true, new CustomerBookPageKey(full.ContactId, 42, "phu huynh")), (outcome.Status, outcome.Total, outcome.TotalIsMore, outcome.Next));
        CustomerBookEntry row = Assert.Single(outcome.Customers);
        Assert.Equal(
            (full.ContactId, "Phụ huynh", "•••567", full.StageId, 3, 4L, 5L, 6L, full.ConversationId),
            (row.ContactId, row.DisplayName, row.MaskedPhone, row.StageId, row.TimesBought, row.LastPurchaseAtUnixMs, row.LastMessageAtUnixMs, row.AddedAtUnixMs, row.ConversationId));
        Assert.Equal(full.ChannelKinds, row.ChannelKinds);
        Assert.Equal(full.TagIds, row.TagIds);
        Assert.Equal(full.AssigneeMemberIds, row.AssigneeMemberIds);

        using ListCustomerBookReply last = new() { Status = OpStatus.Ok, Customers = [full], NextPosition = 42 };
        Assert.Null(CustomerBookClient.CopyList(last).Next);
        using ListCustomerBookReply empty = new() { Status = OpStatus.Ok, HasMore = true };
        Assert.Null(CustomerBookClient.CopyList(empty).Next);
    }
}
