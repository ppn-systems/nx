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
using Nx.Handlers.Mapping;
using Xunit;

namespace Nx.Host.Tests.Omnichannel.Customers;

/// <summary>What the packets of the book of customers ask of the service, and what a customer of it looks like on the wire.</summary>
public sealed class OmnichannelCustomerBookHandlerTests
{
    // Two flags cannot each have their own value at once, so each is the only one set in one row.
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void EveryFieldOfAListRequest_ReachesTheService(bool unassigned, bool ascending)
    {
        using ListCustomerBook packet = new()
        {
            Text = "an",
            StageId = Guid.CreateVersion7(),
            TagIds = [Guid.CreateVersion7()],
            AssigneeMemberId = Guid.CreateVersion7(),
            Unassigned = unassigned,
            Phone = InboxPhoneFilter.WithoutPhone,
            ChannelAccountIds = [Guid.CreateVersion7()],
            Bought = CustomerBoughtFilter.NotBought,
            AddedFromUnixMs = 5,
            AddedToUnixMs = 9,
            Order = CustomerBookOrder.Name,
            Ascending = ascending,
            AfterContactId = Guid.CreateVersion7(),
            AfterPosition = 77,
            Limit = 20,
            AfterName = "binh",
            Page = 3,
        };

        CustomerBookRequest asked = CustomerWireMapper.ToRequest(packet);

        Assert.Equal(
            new CustomerBookRequest(
                "an",
                packet.StageId,
                packet.TagIds,
                packet.AssigneeMemberId,
                unassigned,
                InboxPhoneFilter.WithoutPhone,
                packet.ChannelAccountIds,
                CustomerBoughtFilter.NotBought,
                5,
                9,
                CustomerBookOrder.Name,
                ascending,
                packet.AfterContactId,
                77,
                20,
                "binh",
                3),
            asked);
        Assert.Equal(
            new CustomerDetailsInput(3, 4, 2000, "a@b.vn", MemberGender.Male),
            CustomerWireMapper.ToDetailsInput(3, 4, 2000, "a@b.vn", MemberGender.Male));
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

        CustomerBookRowWire[] wire = CustomerWireMapper.ToWire(
            [full, new CustomerBookRow { ContactId = Guid.CreateVersion7(), DisplayName = "Trống", AddedAt = DateTimeOffset.UnixEpoch }]);

        Assert.Equal(
            (full.ContactId, "Khách", "•••567", full.StageId, 3, 4L, 5L, 6L, full.ConversationId),
            (wire[0].ContactId, wire[0].DisplayName, wire[0].MaskedPhone, wire[0].StageId, wire[0].TimesBought, wire[0].LastPurchaseAtUnixMs, wire[0].LastMessageAtUnixMs, wire[0].AddedAtUnixMs, wire[0].ConversationId));
        Assert.Equal(full.ChannelKinds, wire[0].ChannelKinds);
        Assert.Equal(full.TagIds, wire[0].TagIds);
        Assert.Equal(full.AssigneeMemberIds, wire[0].AssigneeMemberIds);
        Assert.Equal((0L, 0L), (wire[1].LastPurchaseAtUnixMs, wire[1].LastMessageAtUnixMs));

        CustomerDetailsWire details = CustomerWireMapper.ToWire(new CustomerDetails(7, 1, 2, 1990, "c@d.vn", MemberGender.Female));
        Assert.Equal(
            (7L, (byte)1, (byte)2, (short)1990, "c@d.vn", MemberGender.Female),
            (details.Version, details.BirthDay, details.BirthMonth, details.BirthYear, details.Email, details.Gender));
        Assert.Equal(0L, CustomerWireMapper.ToWire((CustomerDetails?)null).Version);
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

        CustomerImportLine line = Assert.Single(CustomerWireMapper.ToImportLines([wire]));

        Assert.Equal(new CustomerImportLine(wire.Id, "Khách", "0901234567", new CustomerDetailsInput(3, 4, 2000, "a@b.vn", MemberGender.Male)), line);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void EveryFilterOfAnExport_ReachesTheService_WithNoPlaceInAList(bool unassigned, bool ascending)
    {
        using ExportCustomers packet = new()
        {
            ExportId = Guid.CreateVersion7(),
            Text = "an",
            StageId = Guid.CreateVersion7(),
            TagIds = [Guid.CreateVersion7()],
            AssigneeMemberId = Guid.CreateVersion7(),
            Unassigned = unassigned,
            Phone = InboxPhoneFilter.WithoutPhone,
            ChannelAccountIds = [Guid.CreateVersion7()],
            Bought = CustomerBoughtFilter.NotBought,
            AddedFromUnixMs = 5,
            AddedToUnixMs = 9,
            Order = CustomerBookOrder.Name,
            Ascending = ascending,
        };

        CustomerBookRequest asked = CustomerWireMapper.ToRequest(packet);

        Assert.Equal(
            new CustomerBookRequest(
                "an", packet.StageId, packet.TagIds, packet.AssigneeMemberId, unassigned, InboxPhoneFilter.WithoutPhone, packet.ChannelAccountIds,
                CustomerBoughtFilter.NotBought, 5, 9, CustomerBookOrder.Name, ascending, Guid.Empty, 0, 0),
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

        CustomerExportRowWire[] wire = CustomerWireMapper.ToWire(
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
