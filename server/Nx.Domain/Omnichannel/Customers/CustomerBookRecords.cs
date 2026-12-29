// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Customers;

namespace Nx.Domain.Omnichannel.Customers;

/// <summary>Who reads the book.</summary>
/// <param name="MemberId">The reading member.</param>
/// <param name="SeesEveryContact">Whether they may see every contact (they may assign conversations).</param>
public sealed record CustomerBookScope(Guid MemberId, bool SeesEveryContact);

/// <summary>The filters, joined by AND, and the order of a read of the book.</summary>
public sealed record CustomerBookQuery
{
    /// <summary>Gets the part of a name searched for; empty = any. Personal data: never logged.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Gets the step the open deal stands on; empty = any.</summary>
    public Guid StageId { get; init; }

    /// <summary>Gets the tags, any of which a customer has; empty = any.</summary>
    public IReadOnlyList<Guid> TagIds { get; init; } = [];

    /// <summary>Gets the member in charge; empty = any.</summary>
    public Guid AssigneeMemberId { get; init; }

    /// <summary>Gets whether only customers nobody is in charge of are read.</summary>
    public bool Unassigned { get; init; }

    /// <summary>Gets whether a phone number is asked for.</summary>
    public InboxPhoneFilter Phone { get; init; }

    /// <summary>Gets the channel accounts, any of which a customer wrote on; empty = any.</summary>
    public IReadOnlyList<Guid> ChannelAccountIds { get; init; } = [];

    /// <summary>Gets whether a won deal is asked for.</summary>
    public CustomerBoughtFilter Bought { get; init; }

    /// <summary>Gets the earliest time of adding.</summary>
    public DateTimeOffset? AddedFrom { get; init; }

    /// <summary>Gets the time of adding that is already too late.</summary>
    public DateTimeOffset? AddedTo { get; init; }

    /// <summary>Gets the order.</summary>
    public CustomerBookOrder Order { get; init; }

    /// <summary>Gets whether the smallest comes first.</summary>
    public bool Ascending { get; init; }
}

/// <summary>Where a page ended.</summary>
/// <param name="ContactId">The last contact.</param>
/// <param name="Position">
/// Its place in the order: a time in microseconds since 1970 (0 = it has none), the times bought, or for the name order 1
/// when it has no name.
/// </param>
/// <param name="Name">For the name order, the row's name as it was ordered by; empty otherwise. Personal data: never logged.</param>
public sealed record CustomerBookCursor(Guid ContactId, long Position, string Name = "");

/// <summary>One customer of the book.</summary>
public sealed record CustomerBookRow
{
    /// <summary>Gets the contact id.</summary>
    public required Guid ContactId { get; init; }

    /// <summary>Gets the name. Personal data: never logged.</summary>
    public required string DisplayName { get; init; }

    /// <summary>Gets the phone with only its last three digits; empty without a phone.</summary>
    public string MaskedPhone { get; init; } = string.Empty;

    /// <summary>Gets the channels of the conversations the reader may see.</summary>
    public IReadOnlyList<ChannelKind> ChannelKinds { get; init; } = [];

    /// <summary>Gets the step of the open deal; empty without one.</summary>
    public Guid StageId { get; init; }

    /// <summary>Gets the tags of the conversations the reader may see.</summary>
    public IReadOnlyList<Guid> TagIds { get; init; } = [];

    /// <summary>Gets the members in charge of the conversations the reader may see.</summary>
    public IReadOnlyList<Guid> AssigneeMemberIds { get; init; } = [];

    /// <summary>Gets how many deals were won.</summary>
    public int TimesBought { get; init; }

    /// <summary>Gets when the last deal was won.</summary>
    public DateTimeOffset? LastPurchaseAt { get; init; }

    /// <summary>Gets when the newest message of any conversation of the customer was sent.</summary>
    public DateTimeOffset? LastMessageAt { get; init; }

    /// <summary>Gets when the customer was added.</summary>
    public DateTimeOffset AddedAt { get; init; }

    /// <summary>Gets the conversation to open; empty when the reader sees none.</summary>
    public Guid ConversationId { get; init; }
}

/// <summary>A page of the book.</summary>
/// <param name="Customers">The rows, in order.</param>
/// <param name="HasMore">Whether more follow.</param>
/// <param name="NextPosition">The place of the last row, see <see cref="CustomerBookCursor"/>.</param>
/// <param name="NextName">The name of the last row, see <see cref="CustomerBookCursor"/>.</param>
public sealed record CustomerBookPage(IReadOnlyList<CustomerBookRow> Customers, bool HasMore, long NextPosition, string NextName = "");

/// <summary>How many customers match.</summary>
/// <param name="Total">The count, at most <see cref="CustomerBookRules.CountCap"/>.</param>
/// <param name="IsMore">Whether more match.</param>
public sealed record CustomerBookCount(int Total, bool IsMore);

/// <summary>What is known about a customer beyond name and phone. Personal data: never logged.</summary>
/// <param name="Version">The version read; a write names it.</param>
/// <param name="BirthDay">Day, 0 without a birthday.</param>
/// <param name="BirthMonth">Month, 0 without a birthday.</param>
/// <param name="BirthYear">Year, 0 when not given.</param>
/// <param name="Email">E-mail address, or empty.</param>
/// <param name="Gender">Gender.</param>
public sealed record CustomerDetails(long Version, byte BirthDay, byte BirthMonth, short BirthYear, string Email, MemberGender Gender);

/// <summary>The details of a contact as stored.</summary>
/// <param name="Details">The details.</param>
/// <param name="IsGroup">Whether the contact is a group, about which nothing is recorded.</param>
public sealed record CustomerDetailsRead(CustomerDetails Details, bool IsGroup);

/// <summary>What a write of details did.</summary>
public enum CustomerDetailsWriteStatus
{
    /// <summary>Written.</summary>
    Ok = 0,

    /// <summary>No such contact, or it was erased.</summary>
    NotFound = 1,

    /// <summary>The contact was merged into another.</summary>
    Merged = 2,

    /// <summary>The details changed since the version named.</summary>
    Stale = 3,

    /// <summary>The contact is a group.</summary>
    Group = 4,
}

/// <summary>A write of details.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Details">The details as they now are, with <c>Ok</c> and <c>Stale</c>.</param>
public sealed record CustomerDetailsWriteResult(CustomerDetailsWriteStatus Status, CustomerDetails? Details);

/// <summary>A customer added by hand.</summary>
/// <param name="ContactId">The new id.</param>
/// <param name="DisplayName">Name.</param>
/// <param name="Phone">Normalized phone, or empty.</param>
/// <param name="Details">Birthday, e-mail and gender; the version is ignored.</param>
/// <param name="CreatedBy">The member who adds.</param>
/// <param name="CreatedAt">The time.</param>
public sealed record NewCustomer(Guid ContactId, string DisplayName, string Phone, CustomerDetails Details, Guid CreatedBy, DateTimeOffset CreatedAt);
