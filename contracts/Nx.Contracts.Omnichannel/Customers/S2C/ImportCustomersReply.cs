// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.Customers.S2C;

/// <summary>
/// Reply to <see cref="C2S.ImportCustomers"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ImportCustomersReply : PacketBase<ImportCustomersReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ImportCustomersReply;

    /// <summary>Operation outcome status; unless <c>Ok</c> no line was written.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>With <c>Ok</c>, the outcome of each line, in the order sent.</summary>
    [SerializeOrder(1)]
    public CustomerImportOutcome[] Outcomes { get; set; } = [];
}
