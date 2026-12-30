// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.StaffRecords.S2C;

/// <summary>Reply to <see cref="C2S.RevealStaffValue"/>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RevealStaffValueReply : PacketBase<RevealStaffValueReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.RevealStaffValueReply;

    /// <summary>Outcome.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>The ID number, tax code or account number.</summary>
    [SerializeOrder(1)]
    public string Value { get; set; } = string.Empty;

    /// <summary>Every salary, when salaries were asked for.</summary>
    [SerializeOrder(2)]
    public StaffSalaryWire[] Salaries { get; set; } = [];
}
