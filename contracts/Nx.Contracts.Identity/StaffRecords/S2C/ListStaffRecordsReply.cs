// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.StaffRecords.S2C;

/// <summary>Reply to <see cref="C2S.ListStaffRecords"/>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListStaffRecordsReply : PacketBase<ListStaffRecordsReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ListStaffRecordsReply;

    /// <summary>Outcome.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Whether protected values work.</summary>
    [SerializeOrder(1)]
    public StaffProtectionState Protection { get; set; }

    /// <summary>The page.</summary>
    [SerializeOrder(2)]
    public StaffRecordRowWire[] Records { get; set; } = [];

    /// <summary>Whether another page follows.</summary>
    [SerializeOrder(3)]
    public bool HasMore { get; set; }

    /// <summary>Cursor of the next page.</summary>
    [SerializeOrder(4)]
    public string NextName { get; set; } = string.Empty;

    /// <summary>Cursor of the next page.</summary>
    [SerializeOrder(5)]
    public Guid NextRecordId { get; set; }
}
