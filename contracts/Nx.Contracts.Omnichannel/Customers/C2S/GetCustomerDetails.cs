// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Customers.C2S;

/// <summary>
/// Reads the details of one customer.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetCustomerDetails : PacketBase<GetCustomerDetails>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.GetCustomerDetails;

    /// <summary>Contact identifier.</summary>
    [SerializeOrder(0)]
    public Guid ContactId { get; set; }
}
