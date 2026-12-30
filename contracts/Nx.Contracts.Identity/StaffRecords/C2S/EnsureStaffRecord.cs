// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.StaffRecords.C2S;

/// <summary>Makes the staff record of an account that has none, named by its display name.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class EnsureStaffRecord : PacketBase<EnsureStaffRecord>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.EnsureStaffRecord;

    /// <summary>The account.</summary>
    [SerializeOrder(0)]
    public Guid AccountMemberId { get; set; }

    /// <summary>Id of the record if one is made, made by the client.</summary>
    [SerializeOrder(1)]
    public Guid RecordId { get; set; }
}
