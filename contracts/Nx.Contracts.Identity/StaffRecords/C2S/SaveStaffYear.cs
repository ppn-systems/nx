// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.StaffRecords.C2S;

/// <summary>Adds or corrects the figures of a year (replies with <c>MutationResult</c>).</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SaveStaffYear : PacketBase<SaveStaffYear>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SaveStaffYear;

    /// <summary>Record id.</summary>
    [SerializeOrder(0)]
    public Guid RecordId { get; set; }

    /// <summary>Version of the record the caller read.</summary>
    [SerializeOrder(1)]
    public long Version { get; set; }

    /// <summary>Row id, made by the client.</summary>
    [SerializeOrder(2)]
    public Guid RowId { get; set; }

    /// <summary>Year.</summary>
    [SerializeOrder(3)]
    public int Year { get; set; }

    /// <summary>Days off, in tenths.</summary>
    [SerializeOrder(4)]
    public int DaysOffTenths { get; set; }

    /// <summary>Overtime hours, in tenths.</summary>
    [SerializeOrder(5)]
    public int OvertimeTenths { get; set; }
}
