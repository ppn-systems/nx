// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.StaffRecords.S2C;

/// <summary>Reply to <see cref="C2S.EnsureStaffRecord"/>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class EnsureStaffRecordReply : PacketBase<EnsureStaffRecordReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.EnsureStaffRecordReply;

    /// <summary>Outcome.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>The record of the account.</summary>
    [SerializeOrder(1)]
    public Guid RecordId { get; set; }
}
