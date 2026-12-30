// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.StaffRecords.S2C;

/// <summary>Reply to <see cref="C2S.GetStaffRetention"/>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetStaffRetentionReply : PacketBase<GetStaffRetentionReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.GetStaffRetentionReply;

    /// <summary>Outcome.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Whole months after the leaving date; <c>0</c> is not set.</summary>
    [SerializeOrder(1)]
    public int Months { get; set; }
}
