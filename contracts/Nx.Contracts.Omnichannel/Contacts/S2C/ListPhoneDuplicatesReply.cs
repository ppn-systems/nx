// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.Contacts.S2C;

/// <summary>
/// Reply to <see cref="C2S.ListPhoneDuplicates"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListPhoneDuplicatesReply : PacketBase<ListPhoneDuplicatesReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ListPhoneDuplicatesReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>At most ten other contacts, the latest conversation first; none carries a phone number.</summary>
    [SerializeOrder(1)]
    public PhoneDuplicateWire[] Duplicates { get; set; } = [];
}
