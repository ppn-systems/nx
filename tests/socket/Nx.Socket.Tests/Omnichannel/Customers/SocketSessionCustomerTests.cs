// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Customers.C2S;
using Nx.Contracts.Omnichannel.Customers.S2C;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.FollowUps;
using Nx.Socket.Omnichannel.Customers;
using Xunit;

namespace Nx.Socket.Tests.Omnichannel.Customers;

public sealed class SocketSessionCustomerTests
{
    [Fact]
    public void List_Populate_RoundTrips_AndWritesEveryFieldOfAPooledRequest()
    {
        Guid stage = Guid.CreateVersion7();
        Guid contact = Guid.CreateVersion7();
        using ListCustomers req = new();
        CustomerSocketClient.PopulateList(
            req,
            new CustomerListQuery(1_800_000_000_123, CustomerListFilter.Today, stage, Mine: true, Limit: 20),
            new CustomerPageKey(contact, true, 1_800_000_000_001));

        using ListCustomers copy = ListCustomers.Deserialize(req.Serialize());

        Assert.Equal(
            (CustomerListFilter.Today, stage, true, 1_800_000_000_123L, contact, true, 1_800_000_000_001L, 20),
            (copy.Filter, copy.StageId, copy.Mine, copy.EndOfDayAtUnixMs, copy.AfterContactId, copy.AfterHasFollowUp, copy.AfterAtUnixMs, copy.Limit));

        CustomerSocketClient.PopulateList(req, new CustomerListQuery(5), null);

        Assert.Equal(
            (CustomerListFilter.All, Guid.Empty, false, 5L, Guid.Empty, false, 0L, 0),
            (req.Filter, req.StageId, req.Mine, req.EndOfDayAtUnixMs, req.AfterContactId, req.AfterHasFollowUp, req.AfterAtUnixMs, req.Limit));
    }

    [Fact]
    public void ClosedDeals_Populate_AndAreCopiedWithTheNextPage()
    {
        Guid pipeline = Guid.CreateVersion7();
        Guid after = Guid.CreateVersion7();
        using ListClosedDeals req = new();
        CustomerSocketClient.PopulateClosed(req, new ClosedDealQuery(DealOutcome.Lost, pipeline, Mine: true, Limit: 7), new ClosedDealPageKey(after, 11));
        using ListClosedDeals copy = ListClosedDeals.Deserialize(req.Serialize());

        Assert.Equal(
            (DealOutcome.Lost, pipeline, true, after, 11L, 7),
            (copy.Outcome, copy.PipelineId, copy.Mine, copy.AfterDealId, copy.AfterClosedAtUnixMs, copy.Limit));

        Guid deal = Guid.CreateVersion7();
        using ListClosedDealsReply reply = new()
        {
            Status = OpStatus.Ok,
            Customers = [new CustomerWire { ContactId = Guid.CreateVersion7(), Deal = new DealWire { DealId = deal, ClosedAtUnixMs = 9 } }],
            HasMore = true,
        };
        using ListClosedDealsReply roundTripped = ListClosedDealsReply.Deserialize(reply.Serialize());

        ClosedDealListOutcome outcome = CustomerSocketClient.CopyClosed(roundTripped);

        Assert.Equal((OpStatus.Ok, 1, new ClosedDealPageKey(deal, 9)), (outcome.Status, outcome.Customers.Count, outcome.Next));
    }

    [Fact]
    public void Totals_Populate_RoundTrips()
    {
        using GetCustomerTotals req = new();
        Guid pipeline = Guid.CreateVersion7();
        CustomerSocketClient.PopulateTotals(req, mine: true, 1_800_000_000_123, pipeline);

        using GetCustomerTotals copy = GetCustomerTotals.Deserialize(req.Serialize());

        Assert.Equal((true, 1_800_000_000_123L, pipeline), (copy.Mine, copy.EndOfDayAtUnixMs, copy.PipelineId));
    }

    [Fact]
    public void Reply_Copy_CarriesEveryField_AndAnEmptyDealOrFollowUpAsNone()
    {
        CustomerWire full = new()
        {
            ContactId = Guid.CreateVersion7(),
            DisplayName = "Phụ huynh",
            ConversationId = Guid.CreateVersion7(),
            ChannelKind = ChannelKind.FacebookPage,
            AssigneeMemberIds = [Guid.CreateVersion7()],
            LastMessageAtUnixMs = 1_800_000_000_002,
            Deal = new DealWire { DealId = Guid.CreateVersion7(), ChangedAtUnixMs = 7 },
            FollowUp = new FollowUpWire { FollowUpId = Guid.CreateVersion7(), DueAtUnixMs = 9 },
        };
        using ListCustomersReply reply = new() { Status = OpStatus.Ok, Customers = [new CustomerWire { ContactId = Guid.CreateVersion7() }, full] };
        using ListCustomersReply roundTripped = ListCustomersReply.Deserialize(reply.Serialize());

        CustomerListOutcome outcome = CustomerSocketClient.CopyList(roundTripped);

        Assert.Equal((OpStatus.Ok, 2, default(CustomerPageKey)), (outcome.Status, outcome.Customers.Count, outcome.Next));
        Assert.Null(outcome.Customers[0].Deal);
        Assert.Null(outcome.Customers[0].FollowUp);
        CustomerSnapshot row = outcome.Customers[1];
        Assert.Equal(
            (full.ContactId, "Phụ huynh", full.ConversationId, ChannelKind.FacebookPage, 1_800_000_000_002L),
            (row.ContactId, row.DisplayName, row.ConversationId, row.ChannelKind, row.LastMessageAtUnixMs));
        Assert.Equal(full.AssigneeMemberIds, row.AssigneeMemberIds);
        Assert.Equal((full.Deal.DealId, full.FollowUp.FollowUpId), (row.Deal!.DealId, row.FollowUp!.FollowUpId));
    }

    [Fact]
    public void TheNextPage_IsAskedAfterTheLastRow_ByItsFollowUp_OrElseByItsDeal()
    {
        CustomerWire withBoth = new()
        {
            ContactId = Guid.CreateVersion7(),
            Deal = new DealWire { DealId = Guid.CreateVersion7(), ChangedAtUnixMs = 7 },
            FollowUp = new FollowUpWire { FollowUpId = Guid.CreateVersion7(), DueAtUnixMs = 9 },
        };
        CustomerWire dealOnly = new() { ContactId = Guid.CreateVersion7(), Deal = new DealWire { DealId = Guid.CreateVersion7(), ChangedAtUnixMs = 7 } };
        using ListCustomersReply due = new() { Status = OpStatus.Ok, Customers = [dealOnly, withBoth], HasMore = true };
        using ListCustomersReply changed = new() { Status = OpStatus.Ok, Customers = [withBoth, dealOnly], HasMore = true };

        Assert.Equal(new CustomerPageKey(withBoth.ContactId, true, 9), CustomerSocketClient.CopyList(due).Next);
        Assert.Equal(new CustomerPageKey(dealOnly.ContactId, false, 7), CustomerSocketClient.CopyList(changed).Next);
    }

    [Fact]
    public void Totals_Copy_CarriesEveryCountAndStep()
    {
        Guid stage = Guid.CreateVersion7();
        using GetCustomerTotalsReply reply = new()
        {
            Status = OpStatus.Ok,
            All = 9,
            Overdue = 4,
            Today = 3,
            WithoutFollowUp = 2,
            Stages = [new CustomerStageTotalWire { StageId = stage, OpenDeals = 5, Amount = 7_000_000_000 }],
        };
        using GetCustomerTotalsReply roundTripped = GetCustomerTotalsReply.Deserialize(reply.Serialize());

        CustomerTotalsOutcome outcome = CustomerSocketClient.CopyTotals(roundTripped);

        Assert.Equal((OpStatus.Ok, 9, 4, 3, 2), (outcome.Status, outcome.All, outcome.Overdue, outcome.Today, outcome.WithoutFollowUp));
        Assert.Equal([new CustomerStageTotalSnapshot(stage, 5, 7_000_000_000)], outcome.Stages);
    }
}
