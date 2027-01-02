// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using Nx.Abstractions.Omnichannel;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel.Contacts;
using Nx.Contracts.Omnichannel.Customers;
using Nx.Contracts.Omnichannel.Customers.C2S;
using Nx.Contracts.Omnichannel.Deals;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Customers;

namespace Nx.Handlers.Mapping;

/// <summary>
/// Maps contacts, customers, the book, its import and its export between the domain and the wire. A full phone number
/// travels only where the method says so or the service has decided that the caller may see it.
/// </summary>
internal static class CustomerWireMapper
{
    /// <summary>Maps a contact profile. The phone is personal data: callers must have checked conversation visibility.</summary>
    public static ContactWire ToWire(ContactProfile contact)
    {
        ArgumentNullException.ThrowIfNull(contact);
        return new ContactWire
        {
            ContactId = contact.Id,
            DisplayName = contact.DisplayName,
            Phone = contact.Phone,
        };
    }

    /// <summary>Maps the contacts with the same phone number; no phone number travels.</summary>
    public static PhoneDuplicateWire[] ToWire(IReadOnlyList<PhoneDuplicate> duplicates)
    {
        ArgumentNullException.ThrowIfNull(duplicates);
        return
        [
            .. duplicates.Select(static duplicate => new PhoneDuplicateWire
            {
                ContactId = duplicate.ContactId,
                DisplayName = duplicate.DisplayName,
                ConversationId = duplicate.ConversationId,
                ChannelAccountId = duplicate.ChannelAccountId,
                ChannelKind = duplicate.ChannelKind,
            }),
        ];
    }

    public static CustomerWire[] ToWire(IReadOnlyList<CustomerRecord> customers)
    {
        ArgumentNullException.ThrowIfNull(customers);
        return
        [
            .. customers.Select(static customer => new CustomerWire
            {
                ContactId = customer.ContactId,
                DisplayName = customer.DisplayName,
                ConversationId = customer.ConversationId,
                ChannelKind = customer.ChannelKind,
                AssigneeMemberIds = [.. customer.AssigneeMemberIds],
                LastMessageAtUnixMs = customer.LastMessageAt?.ToUnixTimeMilliseconds() ?? 0,
                Deal = customer.Deal is null ? new DealWire() : DealWireMapper.ToWire(customer.Deal),
                FollowUp = InboxCatalogWireMapper.ToWire(customer.FollowUp),
            }),
        ];
    }

    public static CustomerBookRowWire[] ToWire(IReadOnlyList<CustomerBookRow> customers)
    {
        ArgumentNullException.ThrowIfNull(customers);
        return
        [
            .. customers.Select(static customer => new CustomerBookRowWire
            {
                ContactId = customer.ContactId,
                DisplayName = customer.DisplayName,
                MaskedPhone = customer.MaskedPhone,
                ChannelKinds = [.. customer.ChannelKinds],
                StageId = customer.StageId,
                TagIds = [.. customer.TagIds],
                AssigneeMemberIds = [.. customer.AssigneeMemberIds],
                TimesBought = customer.TimesBought,
                LastPurchaseAtUnixMs = customer.LastPurchaseAt?.ToUnixTimeMilliseconds() ?? 0,
                LastMessageAtUnixMs = customer.LastMessageAt?.ToUnixTimeMilliseconds() ?? 0,
                AddedAtUnixMs = customer.AddedAt.ToUnixTimeMilliseconds(),
                ConversationId = customer.ConversationId,
            }),
        ];
    }

    public static CustomerImportLine[] ToImportLines(CustomerImportLineWire[] lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return
        [
            .. lines.Select(static line => new CustomerImportLine(
                line.Id,
                line.DisplayName,
                line.PhoneNumber,
                ToDetailsInput(line.BirthDay, line.BirthMonth, line.BirthYear, line.Email, line.Gender))),
        ];
    }

    public static CustomerImportOutcome[] CopyOutcomes(IReadOnlyList<CustomerImportOutcome>? outcomes) => [.. outcomes ?? []];

    public static CustomerExportRowWire[] ToWire(IReadOnlyList<CustomerExportRow> customers)
    {
        ArgumentNullException.ThrowIfNull(customers);
        return
        [
            .. customers.Select(static customer => new CustomerExportRowWire
            {
                ContactId = customer.Row.ContactId,
                DisplayName = customer.Row.DisplayName,
                PhoneNumber = customer.PhoneNumber,
                ChannelKinds = [.. customer.Row.ChannelKinds],
                StageId = customer.Row.StageId,
                TagIds = [.. customer.Row.TagIds],
                AssigneeMemberIds = [.. customer.Row.AssigneeMemberIds],
                TimesBought = customer.Row.TimesBought,
                LastPurchaseAtUnixMs = customer.Row.LastPurchaseAt?.ToUnixTimeMilliseconds() ?? 0,
                LastMessageAtUnixMs = customer.Row.LastMessageAt?.ToUnixTimeMilliseconds() ?? 0,
                AddedAtUnixMs = customer.Row.AddedAt.ToUnixTimeMilliseconds(),
            }),
        ];
    }

    public static CustomerDetailsWire ToWire(CustomerDetails? details)
        => details is null
            ? new CustomerDetailsWire()
            : new CustomerDetailsWire
            {
                Version = details.Version,
                BirthDay = details.BirthDay,
                BirthMonth = details.BirthMonth,
                BirthYear = details.BirthYear,
                Email = details.Email,
                Gender = details.Gender,
            };

    public static CustomerDetailsInput ToDetailsInput(byte day, byte month, short year, string email, MemberGender gender)
        => new(day, month, year, email, gender);

    public static CustomerBookRequest ToRequest(ListCustomerBook packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        return new(
            Text: packet.Text,
            StageId: packet.StageId,
            TagIds: packet.TagIds,
            AssigneeMemberId: packet.AssigneeMemberId,
            Unassigned: packet.Unassigned,
            Phone: packet.Phone,
            ChannelAccountIds: packet.ChannelAccountIds,
            Bought: packet.Bought,
            AddedFromUnixMs: packet.AddedFromUnixMs,
            AddedToUnixMs: packet.AddedToUnixMs,
            Order: packet.Order,
            Ascending: packet.Ascending,
            AfterContactId: packet.AfterContactId,
            AfterPosition: packet.AfterPosition,
            Limit: packet.Limit,
            AfterName: packet.AfterName,
            Page: packet.Page);
    }

    // An export keeps its own place, so no cursor and no page size are read.
    public static CustomerBookRequest ToRequest(ExportCustomers packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        return new(
            Text: packet.Text,
            StageId: packet.StageId,
            TagIds: packet.TagIds,
            AssigneeMemberId: packet.AssigneeMemberId,
            Unassigned: packet.Unassigned,
            Phone: packet.Phone,
            ChannelAccountIds: packet.ChannelAccountIds,
            Bought: packet.Bought,
            AddedFromUnixMs: packet.AddedFromUnixMs,
            AddedToUnixMs: packet.AddedToUnixMs,
            Order: packet.Order,
            Ascending: packet.Ascending,
            AfterContactId: Guid.Empty,
            AfterPosition: 0,
            Limit: 0);
    }

    public static CustomerStageTotalWire[] ToWire(IReadOnlyList<CustomerStageTotal> stages)
    {
        ArgumentNullException.ThrowIfNull(stages);
        return
        [
            .. stages.Select(static stage => new CustomerStageTotalWire
            {
                StageId = stage.StageId,
                OpenDeals = stage.OpenDeals,
                Amount = stage.Amount,
            }),
        ];
    }
}
