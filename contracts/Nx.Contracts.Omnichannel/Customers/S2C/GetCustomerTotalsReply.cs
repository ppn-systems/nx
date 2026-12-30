// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.Customers.S2C;

/// <summary>
/// Reply to <see cref="C2S.GetCustomerTotals"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetCustomerTotalsReply : PacketBase<GetCustomerTotalsReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.GetCustomerTotalsReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Customers in care.</summary>
    [SerializeOrder(1)]
    public int All { get; set; }

    /// <summary>Those with an overdue follow-up.</summary>
    [SerializeOrder(2)]
    public int Overdue { get; set; }

    /// <summary>Those with a follow-up due in the rest of the day.</summary>
    [SerializeOrder(3)]
    public int Today { get; set; }

    /// <summary>Those with an open deal and no follow-up.</summary>
    [SerializeOrder(4)]
    public int WithoutFollowUp { get; set; }

    /// <summary>One entry per step that holds an open deal.</summary>
    [SerializeOrder(5)]
    public CustomerStageTotalWire[] Stages { get; set; } = [];

    /// <summary>Customers with a follow-up and no open deal; counted whichever pipeline was asked for.</summary>
    [SerializeOrder(6)]
    public int WithoutDeal { get; set; }

    /// <summary>Deals won in the last 30 days.</summary>
    [SerializeOrder(7)]
    public int Won { get; set; }

    /// <summary>Deals lost in the last 30 days, those closed by a merge left out.</summary>
    [SerializeOrder(8)]
    public int Lost { get; set; }
}
