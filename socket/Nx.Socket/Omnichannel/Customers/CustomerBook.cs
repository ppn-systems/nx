// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Customers;

namespace Nx.Socket.Omnichannel.Customers;

/// <summary>What a read of the book asks for: the filters, joined by AND, and the order.</summary>
/// <param name="Text">A part of a name, or at least four digits of a phone; empty = any.</param>
/// <param name="StageId">Only those whose open deal stands on this step; empty = any.</param>
/// <param name="TagIds">Any of these tags; none = any.</param>
/// <param name="AssigneeMemberId">Only those this member is in charge of; empty = any.</param>
/// <param name="Unassigned">Only those nobody is in charge of.</param>
/// <param name="Phone">With or without a phone.</param>
/// <param name="ChannelAccountIds">Who wrote on any of these accounts; none = any.</param>
/// <param name="Bought">With or without a won deal.</param>
/// <param name="AddedFromUnixMs">Added at or after this time; 0 = any.</param>
/// <param name="AddedToUnixMs">Added before this time; 0 = any.</param>
/// <param name="Order">The order.</param>
/// <param name="Ascending">Smallest first; not for the order by last message.</param>
/// <param name="Limit">Most rows a page; 0 = the most the server gives.</param>
public sealed record CustomerBookFilter(
    string Text = "",
    Guid StageId = default,
    IReadOnlyList<Guid>? TagIds = null,
    Guid AssigneeMemberId = default,
    bool Unassigned = false,
    InboxPhoneFilter Phone = InboxPhoneFilter.Any,
    IReadOnlyList<Guid>? ChannelAccountIds = null,
    CustomerBoughtFilter Bought = CustomerBoughtFilter.Any,
    long AddedFromUnixMs = 0,
    long AddedToUnixMs = 0,
    CustomerBookOrder Order = CustomerBookOrder.LastMessage,
    bool Ascending = false,
    int Limit = 0)
{
    /// <summary>The page by number, from 1; 0 reads by cursor. A numbered page takes no cursor.</summary>
    public int Page { get; init; }
}

/// <summary>Where a page ended, to ask for the next one.</summary>
/// <param name="ContactId">Contact of the last row.</param>
/// <param name="Position">Its place in the order, as the server gave it.</param>
/// <param name="Name">Its name in the name order, as the server gave it; empty otherwise.</param>
public sealed record CustomerBookPageKey(Guid ContactId, long Position, string Name = "");

/// <summary>Immutable copy of one customer of the book.</summary>
/// <param name="ContactId">Contact identifier.</param>
/// <param name="DisplayName">Name.</param>
/// <param name="MaskedPhone">Phone with its last three digits only; empty without one.</param>
/// <param name="ChannelKinds">Channels of the conversations the caller sees.</param>
/// <param name="StageId">Step of the open deal; empty without one.</param>
/// <param name="TagIds">Tags.</param>
/// <param name="AssigneeMemberIds">Members in charge.</param>
/// <param name="TimesBought">How many deals were won.</param>
/// <param name="LastPurchaseAtUnixMs">When the last was won; 0 = never.</param>
/// <param name="LastMessageAtUnixMs">When the newest message was sent; 0 = never.</param>
/// <param name="AddedAtUnixMs">When the customer was added.</param>
/// <param name="ConversationId">Conversation to open; empty = none the caller sees.</param>
public sealed record CustomerBookEntry(
    Guid ContactId,
    string DisplayName,
    string MaskedPhone,
    IReadOnlyList<ChannelKind> ChannelKinds,
    Guid StageId,
    IReadOnlyList<Guid> TagIds,
    IReadOnlyList<Guid> AssigneeMemberIds,
    int TimesBought,
    long LastPurchaseAtUnixMs,
    long LastMessageAtUnixMs,
    long AddedAtUnixMs,
    Guid ConversationId);

/// <summary>Client outcome of <c>ListCustomerBook</c>.</summary>
/// <param name="Status">Operation outcome.</param>
/// <param name="Customers">The page, in order.</param>
/// <param name="Next">What to ask the next page after; <see langword="null"/> at the end.</param>
/// <param name="Total">With the first page by cursor and with every numbered page, how many match; 0 otherwise.</param>
/// <param name="TotalIsMore">Whether more than <paramref name="Total"/> match.</param>
public sealed record CustomerBookOutcome(
    OpStatus Status,
    IReadOnlyList<CustomerBookEntry> Customers,
    CustomerBookPageKey? Next,
    int Total,
    bool TotalIsMore)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>A customer to add by hand.</summary>
/// <param name="DisplayName">Name.</param>
/// <param name="PhoneNumber">Phone, or empty.</param>
/// <param name="BirthDay">Day, 0 without a birthday.</param>
/// <param name="BirthMonth">Month, 0 without a birthday.</param>
/// <param name="BirthYear">Year, 0 when not given.</param>
/// <param name="Email">E-mail address, or empty.</param>
/// <param name="Gender">Gender.</param>
public sealed record NewCustomerDraft(
    string DisplayName,
    string PhoneNumber = "",
    byte BirthDay = 0,
    byte BirthMonth = 0,
    short BirthYear = 0,
    string Email = "",
    MemberGender Gender = MemberGender.Unspecified);

/// <summary>Client outcome of <c>CreateCustomer</c>.</summary>
/// <param name="Status">Operation outcome.</param>
/// <param name="ContactId">The new customer, or with <c>Conflict</c> the holder of the number the caller may see.</param>
public sealed record CustomerCreateOutcome(OpStatus Status, Guid ContactId)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>Birthday, e-mail and gender of a contact.</summary>
/// <param name="Version">The version read; a write names it.</param>
/// <param name="BirthDay">Day, 0 without a birthday.</param>
/// <param name="BirthMonth">Month, 0 without a birthday.</param>
/// <param name="BirthYear">Year, 0 when not given.</param>
/// <param name="Email">E-mail address, or empty.</param>
/// <param name="Gender">Gender.</param>
public sealed record CustomerDetailsSnapshot(
    long Version,
    byte BirthDay,
    byte BirthMonth,
    short BirthYear,
    string Email,
    MemberGender Gender);

/// <summary>Client outcome of reading or writing details.</summary>
/// <param name="Status">Operation outcome.</param>
/// <param name="Details">The details as they now are.</param>
public sealed record CustomerDetailsOutcome(OpStatus Status, CustomerDetailsSnapshot Details)
{
    /// <summary>Gets a value indicating whether the call succeeded.</summary>
    public bool IsOk => this.Status == OpStatus.Ok;
}

/// <summary>One line of a file to add.</summary>
/// <param name="Id">Made for this line and kept when it is sent again; it becomes the id of the contact.</param>
/// <param name="Customer">The customer.</param>
public sealed record CustomerImportDraft(Guid Id, NewCustomerDraft Customer);

/// <summary>Client outcome of <c>ImportCustomers</c>.</summary>
/// <param name="Status">Operation outcome.</param>
/// <param name="Lines">What happened to each line, in the order sent.</param>
public sealed record CustomerImportResponse(OpStatus Status, IReadOnlyList<CustomerImportOutcome> Lines);

/// <summary>Immutable copy of one customer of an export. Personal data: never logged or stored.</summary>
/// <param name="ContactId">Contact identifier.</param>
/// <param name="DisplayName">Name.</param>
/// <param name="PhoneNumber">Full phone number, or empty.</param>
/// <param name="ChannelKinds">Channels.</param>
/// <param name="StageId">Step of the open deal; empty without one.</param>
/// <param name="TagIds">Tags.</param>
/// <param name="AssigneeMemberIds">Members in charge.</param>
/// <param name="TimesBought">How many deals were won.</param>
/// <param name="LastPurchaseAtUnixMs">When the last was won; 0 = never.</param>
/// <param name="LastMessageAtUnixMs">When the newest message was sent; 0 = never.</param>
/// <param name="AddedAtUnixMs">When the customer was added.</param>
public sealed record CustomerExportEntry(
    Guid ContactId,
    string DisplayName,
    string PhoneNumber,
    IReadOnlyList<ChannelKind> ChannelKinds,
    Guid StageId,
    IReadOnlyList<Guid> TagIds,
    IReadOnlyList<Guid> AssigneeMemberIds,
    int TimesBought,
    long LastPurchaseAtUnixMs,
    long LastMessageAtUnixMs,
    long AddedAtUnixMs);

/// <summary>Client outcome of <c>ExportCustomers</c>.</summary>
/// <param name="Status">Operation outcome; <c>NotFound</c> = the export is gone, start again.</param>
/// <param name="ExportId">What to ask the next page with.</param>
/// <param name="Customers">The page, in order.</param>
/// <param name="HasMore">Whether more follow.</param>
/// <param name="Total">With the first page, how many the export holds.</param>
/// <param name="TooMany">More match than one export holds; nothing was read.</param>
public sealed record CustomerExportPage(
    OpStatus Status,
    Guid ExportId,
    IReadOnlyList<CustomerExportEntry> Customers,
    bool HasMore,
    int Total,
    bool TooMany);
