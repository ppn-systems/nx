// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.Members.S2C;

/// <summary>
/// Reply to <see cref="C2S.ProvisionMember"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ProvisionMemberReply : PacketBase<ProvisionMemberReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ProvisionMemberReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Newly provisioned member identifier.</summary>
    [SerializeOrder(1)]
    public Guid MemberId { get; set; }

    /// <summary>The length the organization asks for, when the initial password was too short; else <c>0</c>.</summary>
    [SerializeOrder(2)]
    public int MinPasswordLength { get; set; }
}
