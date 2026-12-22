// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.Members.S2C;

/// <summary>
/// Reply to <see cref="C2S.ListOrganizationMembers"/> carrying active organization members.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListOrganizationMembersReply : PacketBase<ListOrganizationMembersReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ListOrganizationMembersReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Active members in the caller's organization.</summary>
    [SerializeOrder(1)]
    public OrganizationMemberWire[] Members { get; set; } = [];
}
