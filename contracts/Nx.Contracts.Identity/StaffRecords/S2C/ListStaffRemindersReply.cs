// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.StaffRecords.S2C;

/// <summary>Reply to <see cref="C2S.ListStaffReminders"/>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListStaffRemindersReply : PacketBase<ListStaffRemindersReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ListStaffRemindersReply;

    /// <summary>Outcome.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>The server's date as <c>yyyymmdd</c>.</summary>
    [SerializeOrder(1)]
    public int Today { get; set; }

    /// <summary>The page.</summary>
    [SerializeOrder(2)]
    public StaffReminderRowWire[] Rows { get; set; } = [];

    /// <summary>Whether another page follows.</summary>
    [SerializeOrder(3)]
    public bool HasMore { get; set; }
}
