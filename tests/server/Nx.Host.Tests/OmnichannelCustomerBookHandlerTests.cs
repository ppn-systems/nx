// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Customers.C2S;
using Nx.Domain.Omnichannel.Customers;
using Nx.Handlers.Internal;
using Xunit;

namespace Nx.Host.Tests;

/// <summary>What the packets of the book of customers ask of the service, and what a customer of it looks like on the wire.</summary>
public sealed class OmnichannelCustomerBookHandlerTests
{
    [Fact]
    public void EveryFieldOfAListRequest_ReachesTheService()
    {
        using ListCustomerBook packet = new()
        {
            Text = "an",
            StageId = Guid.CreateVersion7(),
            TagIds = [Guid.CreateVersion7()],
            AssigneeMemberId = Guid.CreateVersion7(),
            Unassigned = true,
            Phone = InboxPhoneFilter.WithoutPhone,
            ChannelAccountIds = [Guid.CreateVersion7()],
            Bought = CustomerBoughtFilter.NotBought,
            AddedFromUnixMs = 5,
            AddedToUnixMs = 9,
            Order = CustomerBookOrder.Name,
            Ascending = true,
            AfterContactId = Guid.CreateVersion7(),
            AfterPosition = 77,
            Limit = 20,
            AfterName = "an",
        };

        CustomerBookRequest asked = OmnichannelWireMapper.ToRequest(packet);

        Assert.Equal(
            new CustomerBookRequest(
                "an",
                packet.StageId,
                packet.TagIds,
                packet.AssigneeMemberId,
                true,
                InboxPhoneFilter.WithoutPhone,
                packet.ChannelAccountIds,
                CustomerBoughtFilter.NotBought,
                5,
                9,
                CustomerBookOrder.Name,
                true,
                packet.AfterContactId,
                77,
                20,
                "an"),
            asked);
        Assert.Equal(
            new CustomerDetailsInput(3, 4, 2000, "a@b.vn", MemberGender.Male),
            OmnichannelWireMapper.ToDetailsInput(3, 4, 2000, "a@b.vn", MemberGender.Male));
    }

    [Fact]
    public void ARowAndTheDetails_AreOnTheWireWithEveryField_AndWhatIsMissingAsEmpty()
    {
        CustomerBookRow full = new()
        {
            ContactId = Guid.CreateVersion7(),
            DisplayName = "Khách",
            MaskedPhone = "•••567",
            ChannelKinds = [ChannelKind.FacebookPage],
            StageId = Guid.CreateVersion7(),
            TagIds = [Guid.CreateVersion7()],
            AssigneeMemberIds = [Guid.CreateVersion7()],
            TimesBought = 3,
            LastPurchaseAt = DateTimeOffset.FromUnixTimeMilliseconds(4),
            LastMessageAt = DateTimeOffset.FromUnixTimeMilliseconds(5),
            AddedAt = DateTimeOffset.FromUnixTimeMilliseconds(6),
            ConversationId = Guid.CreateVersion7(),
        };

        CustomerBookRowWire[] wire = OmnichannelWireMapper.ToWire(
            [full, new CustomerBookRow { ContactId = Guid.CreateVersion7(), DisplayName = "Trống", AddedAt = DateTimeOffset.UnixEpoch }]);

        Assert.Equal(
            (full.ContactId, "Khách", "•••567", full.StageId, 3, 4L, 5L, 6L, full.ConversationId),
            (wire[0].ContactId, wire[0].DisplayName, wire[0].MaskedPhone, wire[0].StageId, wire[0].TimesBought, wire[0].LastPurchaseAtUnixMs, wire[0].LastMessageAtUnixMs, wire[0].AddedAtUnixMs, wire[0].ConversationId));
        Assert.Equal(full.ChannelKinds, wire[0].ChannelKinds);
        Assert.Equal(full.TagIds, wire[0].TagIds);
        Assert.Equal(full.AssigneeMemberIds, wire[0].AssigneeMemberIds);
        Assert.Equal((0L, 0L), (wire[1].LastPurchaseAtUnixMs, wire[1].LastMessageAtUnixMs));

        CustomerDetailsWire details = OmnichannelWireMapper.ToWire(new CustomerDetails(7, 1, 2, 1990, "c@d.vn", MemberGender.Female));
        Assert.Equal(
            (7L, (byte)1, (byte)2, (short)1990, "c@d.vn", MemberGender.Female),
            (details.Version, details.BirthDay, details.BirthMonth, details.BirthYear, details.Email, details.Gender));
        Assert.Equal(0L, OmnichannelWireMapper.ToWire((CustomerDetails?)null).Version);
    }
}
