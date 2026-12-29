// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.Customers.S2C;

/// <summary>
/// Reply to <see cref="C2S.CreateCustomer"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CreateCustomerReply : PacketBase<CreateCustomerReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.CreateCustomerReply;

    /// <summary>Operation outcome status; <c>Conflict</c> = the phone number is in use.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>The new customer; with <c>Conflict</c> the one that has the number, or <see cref="Guid.Empty"/> when the caller may not see it.</summary>
    [SerializeOrder(1)]
    public Guid ContactId { get; set; }
}
