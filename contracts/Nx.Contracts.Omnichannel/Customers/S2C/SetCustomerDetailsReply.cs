// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.Customers.S2C;

/// <summary>
/// Reply to <see cref="C2S.SetCustomerDetails"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetCustomerDetailsReply : PacketBase<SetCustomerDetailsReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SetCustomerDetailsReply;

    /// <summary>Operation outcome status; <c>Stale</c> = the details changed since they were read.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>The details as they now are, with <c>Ok</c> and <c>Stale</c>.</summary>
    [SerializeOrder(1)]
    public CustomerDetailsWire Details { get; set; } = new();
}
