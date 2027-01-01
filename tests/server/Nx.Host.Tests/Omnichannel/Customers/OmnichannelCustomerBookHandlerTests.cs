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

namespace Nx.Host.Tests.Omnichannel.Customers;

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
            Page = 3,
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
                "an",
                3),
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

    [Fact]
    public void EveryFieldOfAnImportedLine_ReachesTheService()
    {
        CustomerImportLineWire wire = new()
        {
            Id = Guid.CreateVersion7(),
            DisplayName = "Khách",
            PhoneNumber = "0901234567",
            BirthDay = 3,
            BirthMonth = 4,
            BirthYear = 2000,
            Email = "a@b.vn",
            Gender = MemberGender.Male,
        };

        CustomerImportLine line = Assert.Single(OmnichannelWireMapper.ToImportLines([wire]));

        Assert.Equal(new CustomerImportLine(wire.Id, "Khách", "0901234567", new CustomerDetailsInput(3, 4, 2000, "a@b.vn", MemberGender.Male)), line);
    }

    [Fact]
    public void EveryFilterOfAnExport_ReachesTheService_WithNoPlaceInAList()
    {
        using ExportCustomers packet = new()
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
        };

        CustomerBookRequest asked = OmnichannelWireMapper.ToRequest(packet);

        Assert.Equal(
            new CustomerBookRequest(
                "an", packet.StageId, packet.TagIds, packet.AssigneeMemberId, true, InboxPhoneFilter.WithoutPhone, packet.ChannelAccountIds,
                CustomerBoughtFilter.NotBought, 5, 9, CustomerBookOrder.Name, true, Guid.Empty, 0, 0),
            asked);
    }

    [Fact]
    public void ARowOfAnExport_IsOnTheWireWithEveryField_AndTheFullNumber()
    {
        CustomerBookRow row = new()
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
        };

        CustomerExportRowWire[] wire = OmnichannelWireMapper.ToWire(
            [new CustomerExportRow(row, "0901234567"), new CustomerExportRow(new CustomerBookRow { ContactId = Guid.CreateVersion7(), DisplayName = "Trống" }, string.Empty)]);

        Assert.Equal(
            (row.ContactId, "Khách", "0901234567", row.StageId, 3, 4L, 5L, 6L),
            (wire[0].ContactId, wire[0].DisplayName, wire[0].PhoneNumber, wire[0].StageId, wire[0].TimesBought, wire[0].LastPurchaseAtUnixMs, wire[0].LastMessageAtUnixMs, wire[0].AddedAtUnixMs));
        Assert.Equal(row.ChannelKinds, wire[0].ChannelKinds);
        Assert.Equal(row.TagIds, wire[0].TagIds);
        Assert.Equal(row.AssigneeMemberIds, wire[0].AssigneeMemberIds);
        Assert.Equal((0L, 0L), (wire[1].LastPurchaseAtUnixMs, wire[1].LastMessageAtUnixMs));
    }
}
