// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Contracts.Omnichannel.Customers;

namespace Nx.UI.Core.Omnichannel;

/// <summary>What the book of customers is asked for; every filter set must hold.</summary>
public sealed record CustomerBookRequest
{
    /// <summary>Gets a part of a name, or digits of a phone; empty = any.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>Gets the step the open deal must stand on; empty = any.</summary>
    public Guid StageId { get; init; }

    /// <summary>Gets the tags of which the customer must have one.</summary>
    public IReadOnlyList<Guid> TagIds { get; init; } = [];

    /// <summary>Gets the member in charge; empty = any.</summary>
    public Guid AssigneeMemberId { get; init; }

    /// <summary>Gets a value indicating whether only customers nobody is in charge of are wanted.</summary>
    public bool Unassigned { get; init; }

    /// <summary>Gets whether the customer must have a phone number.</summary>
    public InboxPhoneFilter Phone { get; init; }

    /// <summary>Gets the channel accounts of which the customer must have written on one.</summary>
    public IReadOnlyList<Guid> ChannelAccountIds { get; init; } = [];

    /// <summary>Gets whether the customer must have bought.</summary>
    public CustomerBoughtFilter Bought { get; init; }

    /// <summary>Gets the earliest instant the customer was added; 0 = no bound.</summary>
    public long AddedFromUnixMs { get; init; }

    /// <summary>Gets the instant the customer must be added before; 0 = no bound.</summary>
    public long AddedToUnixMs { get; init; }

    /// <summary>Gets the order.</summary>
    public CustomerBookOrder Order { get; init; }

    /// <summary>Gets a value indicating whether the smallest comes first.</summary>
    public bool Ascending { get; init; }
}

/// <summary>Where a page of the book ended.</summary>
/// <param name="ContactId">Contact the next page starts after.</param>
/// <param name="Position">An opaque value of the server's order.</param>
/// <param name="Name">The name of the server's name order; empty otherwise.</param>
public sealed record CustomerBookKey(Guid ContactId, long Position, string Name = "");

/// <summary>One customer of the book.</summary>
public sealed record CustomerBookRow
{
    /// <summary>Gets the customer.</summary>
    public required Guid ContactId { get; init; }

    /// <summary>Gets the name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Gets the phone with its last digits only; empty without one.</summary>
    public string MaskedPhone { get; init; } = string.Empty;

    /// <summary>Gets the channels of the conversations the member sees.</summary>
    public IReadOnlyList<ChannelKind> Channels { get; init; } = [];

    /// <summary>Gets the step of the open deal; empty without one.</summary>
    public Guid StageId { get; init; }

    /// <summary>Gets the tags.</summary>
    public IReadOnlyList<Guid> TagIds { get; init; } = [];

    /// <summary>Gets the members in charge.</summary>
    public IReadOnlyList<Guid> AssigneeIds { get; init; } = [];

    /// <summary>Gets how many deals were won.</summary>
    public int TimesBought { get; init; }

    /// <summary>Gets when the last was won.</summary>
    public DateTimeOffset? LastPurchaseAtUtc { get; init; }

    /// <summary>Gets when the newest message was sent.</summary>
    public DateTimeOffset? LastMessageAtUtc { get; init; }

    /// <summary>Gets the conversation to open; empty = none the member sees.</summary>
    public Guid ConversationId { get; init; }
}

/// <summary>One page of the book.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Customers">The page, in order.</param>
/// <param name="Next">What to ask the next page after; <see langword="null"/> at the end.</param>
/// <param name="Total">With the first page, how many match.</param>
/// <param name="TotalIsMore">Whether more than <paramref name="Total"/> match.</param>
public sealed record CustomerBookPage(OpStatus Status, IReadOnlyList<CustomerBookRow> Customers, CustomerBookKey? Next, int Total = 0, bool TotalIsMore = false);

/// <summary>Birthday, e-mail and gender of a customer.</summary>
/// <param name="Version">The version read; a write names it.</param>
/// <param name="BirthDay">Day, 0 without a birthday.</param>
/// <param name="BirthMonth">Month, 0 without a birthday.</param>
/// <param name="BirthYear">Year, 0 when not given.</param>
/// <param name="Email">E-mail address, or empty.</param>
/// <param name="Gender">Gender.</param>
public sealed record CustomerDetails(long Version, byte BirthDay, byte BirthMonth, short BirthYear, string Email, MemberGender Gender);

/// <summary>What became of reading or writing details; a stale write brings the details as they are now.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Details">The details as they now are, when the server said them.</param>
public sealed record CustomerDetailsAnswer(OpStatus Status, CustomerDetails? Details);

/// <summary>A customer to add by hand.</summary>
/// <param name="Name">Name.</param>
/// <param name="Phone">Phone, or empty.</param>
/// <param name="BirthDay">Day, 0 without a birthday.</param>
/// <param name="BirthMonth">Month, 0 without a birthday.</param>
/// <param name="BirthYear">Year, 0 when not given.</param>
/// <param name="Email">E-mail address, or empty.</param>
/// <param name="Gender">Gender.</param>
public sealed record NewCustomer(string Name, string Phone, byte BirthDay, byte BirthMonth, short BirthYear, string Email, MemberGender Gender);

/// <summary>What became of an add.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="ContactId">The new customer, or with <see cref="OpStatus.Conflict"/> the holder of the number the member may see.</param>
public sealed record CustomerAddOutcome(OpStatus Status, Guid ContactId);

/// <summary>The name and the full phone of a customer.</summary>
/// <param name="Status">Outcome.</param>
/// <param name="Name">Name.</param>
/// <param name="Phone">Phone, or empty.</param>
public sealed record CustomerContact(OpStatus Status, string Name, string Phone);

/// <summary>A channel account the book can be narrowed to.</summary>
/// <param name="ChannelAccountId">Account.</param>
/// <param name="Name">Its name.</param>
public sealed record CustomerChannelAccount(Guid ChannelAccountId, string Name);
