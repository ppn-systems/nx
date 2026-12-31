// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.StaffRecords.C2S;

/// <summary>Lists what is due, the earliest due date first, 50 a page.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListStaffReminders : PacketBase<ListStaffReminders>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ListStaffReminders;

    /// <summary>One kind, or every kind.</summary>
    [SerializeOrder(0)]
    public StaffReminderKind Kind { get; set; }

    /// <summary>The hidden ones instead of those not hidden.</summary>
    [SerializeOrder(1)]
    public bool HiddenOnly { get; set; }

    /// <summary>Cursor: the due date of the last row read; <c>0</c> for the first page.</summary>
    [SerializeOrder(2)]
    public int AfterDueDate { get; set; }

    /// <summary>Cursor: the record of the last row read.</summary>
    [SerializeOrder(3)]
    public Guid AfterRecordId { get; set; }

    /// <summary>Cursor: the kind of the last row read.</summary>
    [SerializeOrder(4)]
    public StaffReminderKind AfterKind { get; set; }
}
