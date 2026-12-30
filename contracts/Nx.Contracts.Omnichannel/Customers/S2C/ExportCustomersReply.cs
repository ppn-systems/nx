// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.Customers.S2C;

/// <summary>
/// Reply to <see cref="C2S.ExportCustomers"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ExportCustomersReply : PacketBase<ExportCustomersReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ExportCustomersReply;

    /// <summary>Operation outcome status; <c>NotFound</c> = the export named is gone, start again.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>What to send as <c>ExportId</c> for the next page.</summary>
    [SerializeOrder(1)]
    public Guid ExportId { get; set; }

    /// <summary>The page, in order.</summary>
    [SerializeOrder(2)]
    public CustomerExportRowWire[] Customers { get; set; } = [];

    /// <summary>Whether more customers follow this page.</summary>
    [SerializeOrder(3)]
    public bool HasMore { get; set; }

    /// <summary>On the first page, how many customers the export holds.</summary>
    [SerializeOrder(4)]
    public int Total { get; set; }

    /// <summary>More than 10,000 customers match: nothing is read, filter them further.</summary>
    [SerializeOrder(5)]
    public bool TooMany { get; set; }
}
