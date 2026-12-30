// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Customers.C2S;

/// <summary>
/// Reads one page of the customers in care that the caller may see: those with a follow-up first, by due time, then those
/// without one, by the time the deal last changed, oldest first. The next page starts after the last row of this one.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListCustomers : PacketBase<ListCustomers>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ListCustomers;

    /// <summary>Which customers.</summary>
    [SerializeOrder(0)]
    public CustomerListFilter Filter { get; set; }

    /// <summary>Only customers whose open deal stands on this step; <see cref="Guid.Empty"/> = any.</summary>
    [SerializeOrder(1)]
    public Guid StageId { get; set; }

    /// <summary>Only the caller's own: the follow-up is for them, or a conversation of the contact is assigned to them.</summary>
    [SerializeOrder(2)]
    public bool Mine { get; set; }

    /// <summary>The end of the caller's day, in Unix milliseconds; within the next 26 hours.</summary>
    [SerializeOrder(3)]
    public long EndOfDayAtUnixMs { get; set; }

    /// <summary>Contact of the last row of the previous page; <see cref="Guid.Empty"/> = the first page.</summary>
    [SerializeOrder(4)]
    public Guid AfterContactId { get; set; }

    /// <summary>Whether that row had a follow-up.</summary>
    [SerializeOrder(5)]
    public bool AfterHasFollowUp { get; set; }

    /// <summary>That row's due time, or without a follow-up the time its deal last changed, in Unix milliseconds.</summary>
    [SerializeOrder(6)]
    public long AfterAtUnixMs { get; set; }

    /// <summary>Most rows wanted; at most 50 are returned, and <c>0</c> means 50.</summary>
    [SerializeOrder(7)]
    public int Limit { get; set; }

    /// <summary>Only customers whose open deal stands in this pipeline; <see cref="Guid.Empty"/> = any.</summary>
    [SerializeOrder(8)]
    public Guid PipelineId { get; set; }
}
