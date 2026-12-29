// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Omnichannel.Conversations;

namespace Nx.Contracts.Omnichannel.Customers.C2S;

/// <summary>
/// Reads the customers of a search for a file, page by page, with full phone numbers. With an empty <see cref="ExportId"/>
/// it starts an export from the filters and order given, which is audited before the first number leaves the server. With
/// the id of the reply it reads the next page; the server keeps the filters and the place, and ignores those sent.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ExportCustomers : PacketBase<ExportCustomers>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Text"/>; the service trims before checking.</summary>
    public const int MaxText = 100 + WireBounds.TextSlack;

    /// <summary>Most tags a request may name.</summary>
    public const int MaxTagIds = 10;

    /// <summary>Most channel accounts a request may name.</summary>
    public const int MaxChannelAccountIds = 20;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ExportCustomers;

    /// <summary>The export to go on with; <see cref="Guid.Empty"/> = start one.</summary>
    [SerializeOrder(0)]
    public Guid ExportId { get; set; }

    /// <summary>Part of the name, or at least four digits of the phone. Empty = any.</summary>
    [SerializeOrder(1)]
    public string Text { get; set; } = string.Empty;

    /// <summary>Only customers whose open deal stands on this step; <see cref="Guid.Empty"/> = any.</summary>
    [SerializeOrder(2)]
    public Guid StageId { get; set; }

    /// <summary>Only customers with any of these tags; empty = any.</summary>
    [SerializeOrder(3)]
    public Guid[] TagIds { get; set; } = [];

    /// <summary>Only customers this member is in charge of; <see cref="Guid.Empty"/> = any.</summary>
    [SerializeOrder(4)]
    public Guid AssigneeMemberId { get; set; }

    /// <summary>Only customers nobody is in charge of; not together with <see cref="AssigneeMemberId"/>.</summary>
    [SerializeOrder(5)]
    public bool Unassigned { get; set; }

    /// <summary>With or without a phone number.</summary>
    [SerializeOrder(6)]
    public InboxPhoneFilter Phone { get; set; }

    /// <summary>Only customers with a conversation on one of these channel accounts; empty = all.</summary>
    [SerializeOrder(7)]
    public Guid[] ChannelAccountIds { get; set; } = [];

    /// <summary>Whether they have a won deal.</summary>
    [SerializeOrder(8)]
    public CustomerBoughtFilter Bought { get; set; }

    /// <summary>Added at or after this instant, in Unix milliseconds; <c>0</c> = no bound.</summary>
    [SerializeOrder(9)]
    public long AddedFromUnixMs { get; set; }

    /// <summary>Added before this instant; <c>0</c> = no bound.</summary>
    [SerializeOrder(10)]
    public long AddedToUnixMs { get; set; }

    /// <summary>What the rows are ordered by.</summary>
    [SerializeOrder(11)]
    public CustomerBookOrder Order { get; set; }

    /// <summary>Smallest first; not for <see cref="CustomerBookOrder.LastMessage"/>.</summary>
    [SerializeOrder(12)]
    public bool Ascending { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Text, MaxText) || !WireBounds.Within(this.TagIds, MaxTagIds) || !WireBounds.Within(this.ChannelAccountIds, MaxChannelAccountIds))
        {
            failureReason = "A field exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
