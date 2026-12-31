// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.StaffRecords.S2C;

/// <summary>Reply to <see cref="C2S.CountStaffReminders"/>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CountStaffRemindersReply : PacketBase<CountStaffRemindersReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.CountStaffRemindersReply;

    /// <summary>Outcome.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>The server's date as <c>yyyymmdd</c>.</summary>
    [SerializeOrder(1)]
    public int Today { get; set; }

    /// <summary>Why no retention term is told.</summary>
    [SerializeOrder(2)]
    public StaffReminderSilence Silence { get; set; }

    /// <summary>One entry per kind.</summary>
    [SerializeOrder(3)]
    public StaffReminderCountWire[] Counts { get; set; } = [];
}
