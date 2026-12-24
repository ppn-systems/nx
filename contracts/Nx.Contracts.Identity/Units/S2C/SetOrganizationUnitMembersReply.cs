// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.Units.S2C;

/// <summary>Reply to <see cref="C2S.SetOrganizationUnitMembers"/>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetOrganizationUnitMembersReply : PacketBase<SetOrganizationUnitMembersReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SetOrganizationUnitMembersReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Members this command newly assigned.</summary>
    [SerializeOrder(1)]
    public int Added { get; set; }

    /// <summary>Members this command unassigned.</summary>
    [SerializeOrder(2)]
    public int Removed { get; set; }
}
