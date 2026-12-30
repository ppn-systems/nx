// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.StaffRecords.C2S;

/// <summary>Makes one of two records of the same person: the empty one goes, the other stays and takes over the account.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class MergeStaffRecords : PacketBase<MergeStaffRecords>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.MergeStaffRecords;

    /// <summary>One record.</summary>
    [SerializeOrder(0)]
    public Guid FirstRecordId { get; set; }

    /// <summary>Version of it the caller read.</summary>
    [SerializeOrder(1)]
    public long FirstVersion { get; set; }

    /// <summary>The other record; it goes when both are empty.</summary>
    [SerializeOrder(2)]
    public Guid SecondRecordId { get; set; }

    /// <summary>Version of it the caller read.</summary>
    [SerializeOrder(3)]
    public long SecondVersion { get; set; }
}
