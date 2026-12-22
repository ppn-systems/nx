// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.Members.S2C;

/// <summary>
/// Server reply carrying the caller's updated profile.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpdateOwnProfileReply : PacketBase<UpdateOwnProfileReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.UpdateOwnProfileReply;

    /// <summary>Operation status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Updated member profile.</summary>
    [SerializeOrder(1)]
    public MemberProfileWire Profile { get; set; } = MemberProfileWire.Create();
}
