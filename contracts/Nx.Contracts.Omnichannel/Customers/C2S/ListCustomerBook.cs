// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Paging;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Omnichannel.Conversations;

namespace Nx.Contracts.Omnichannel.Customers.C2S;

/// <summary>
/// Reads one page of the book of customers: every person who is a contact of the organization, that the caller may see, and that
/// passes every filter set. Groups are not people and are not in it. The next page starts after the last row of this one, with
/// the <c>NextPosition</c> and <c>NextName</c> of the reply, sent with the same filters and order.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListCustomerBook : PacketBase<ListCustomerBook>, IPacketStaticOpcode, IPacketValidatable, IPagedRequest
{
    /// <summary>Wire-level bound for <see cref="Text"/>; the service trims before checking.</summary>
    public const int MaxText = 100 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="AfterName"/>: 200 characters, each at most two code units.</summary>
    public const int MaxAfterName = 400;

    /// <summary>Most tags a request may name.</summary>
    public const int MaxTagIds = 10;

    /// <summary>Most channel accounts a request may name.</summary>
    public const int MaxChannelAccountIds = 20;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ListCustomerBook;

    /// <summary>Part of the name, accents or not; or at least four digits of the phone. Empty = any.</summary>
    [SerializeOrder(0)]
    public string Text { get; set; } = string.Empty;

    /// <summary>Only customers whose open deal stands on this step; <see cref="Guid.Empty"/> = any.</summary>
    [SerializeOrder(1)]
    public Guid StageId { get; set; }

    /// <summary>Only customers with any of these tags; empty = any.</summary>
    [SerializeOrder(2)]
    public Guid[] TagIds { get; set; } = [];

    /// <summary>Only customers this member is in charge of; <see cref="Guid.Empty"/> = any.</summary>
    [SerializeOrder(3)]
    public Guid AssigneeMemberId { get; set; }

    /// <summary>Only customers nobody is in charge of; not together with <see cref="AssigneeMemberId"/>.</summary>
    [SerializeOrder(4)]
    public bool Unassigned { get; set; }

    /// <summary>With or without a phone number.</summary>
    [SerializeOrder(5)]
    public InboxPhoneFilter Phone { get; set; }

    /// <summary>Only customers with a conversation on one of these channel accounts; empty = all.</summary>
    [SerializeOrder(6)]
    public Guid[] ChannelAccountIds { get; set; } = [];

    /// <summary>Whether they have a won deal.</summary>
    [SerializeOrder(7)]
    public CustomerBoughtFilter Bought { get; set; }

    /// <summary>Added at or after this instant, in Unix milliseconds; <c>0</c> = no bound.</summary>
    [SerializeOrder(8)]
    public long AddedFromUnixMs { get; set; }

    /// <summary>Added before this instant, which is itself left out; <c>0</c> = no bound.</summary>
    [SerializeOrder(9)]
    public long AddedToUnixMs { get; set; }

    /// <summary>What the rows are ordered by.</summary>
    [SerializeOrder(10)]
    public CustomerBookOrder Order { get; set; }

    /// <summary>Smallest first; not for <see cref="CustomerBookOrder.LastMessage"/>.</summary>
    [SerializeOrder(11)]
    public bool Ascending { get; set; }

    /// <summary>Contact of the last row of the previous page; <see cref="Guid.Empty"/> = the first page.</summary>
    [SerializeOrder(12)]
    public Guid AfterContactId { get; set; }

    /// <summary><c>NextPosition</c> of the page before, unchanged.</summary>
    [SerializeOrder(13)]
    public long AfterPosition { get; set; }

    /// <summary>Most rows wanted; by cursor at most 50 are returned, by page number at most 100; <c>0</c> means 50.</summary>
    [SerializeOrder(14)]
    public int Limit { get; set; }

    /// <summary><c>NextName</c> of the page before, unchanged.</summary>
    [SerializeOrder(15)]
    public string AfterName { get; set; } = string.Empty;

    /// <inheritdoc />
    [SerializeOrder(16)]
    public int Page { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Text, MaxText) || !WireBounds.Within(this.AfterName, MaxAfterName) || !WireBounds.Within(this.TagIds, MaxTagIds) || !WireBounds.Within(this.ChannelAccountIds, MaxChannelAccountIds))
        {
            failureReason = "A field exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
