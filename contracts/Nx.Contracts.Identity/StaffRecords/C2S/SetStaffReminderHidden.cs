// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.StaffRecords.C2S;

/// <summary>Hides one reminder for a while, or shows it again (replies with <c>MutationResult</c>).</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetStaffReminderHidden : PacketBase<SetStaffReminderHidden>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SetStaffReminderHidden;

    /// <summary>Record id.</summary>
    [SerializeOrder(0)]
    public Guid RecordId { get; set; }

    /// <summary>The kind.</summary>
    [SerializeOrder(1)]
    public StaffReminderKind Kind { get; set; }

    /// <summary>The due date that was seen, as <c>yyyymmdd</c>.</summary>
    [SerializeOrder(2)]
    public int DueDate { get; set; }

    /// <summary>Hide, or show again.</summary>
    [SerializeOrder(3)]
    public bool Hidden { get; set; }
}
