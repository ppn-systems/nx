// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.StaffRecords.S2C;

/// <summary>Reply to <see cref="C2S.GetStaffRecord"/>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetStaffRecordReply : PacketBase<GetStaffRecordReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.GetStaffRecordReply;

    /// <summary>Outcome.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Whether protected values work.</summary>
    [SerializeOrder(1)]
    public StaffProtectionState Protection { get; set; }

    /// <summary>Record id.</summary>
    [SerializeOrder(2)]
    public Guid RecordId { get; set; }

    /// <summary>Version a write must name.</summary>
    [SerializeOrder(3)]
    public long Version { get; set; }

    /// <summary>Linked account, or empty.</summary>
    [SerializeOrder(4)]
    public Guid AccountMemberId { get; set; }

    /// <summary>Name of the linked account.</summary>
    [SerializeOrder(5)]
    public string AccountName { get; set; } = string.Empty;

    /// <summary>Whether the record may be deleted as made by mistake.</summary>
    [SerializeOrder(6)]
    public bool RemovableAsMistake { get; set; }

    /// <summary>Whether the retention term after leaving is over.</summary>
    [SerializeOrder(7)]
    public bool RetentionOver { get; set; }

    /// <summary>Personal section.</summary>
    [SerializeOrder(8)]
    public StaffPersonalWire Personal { get; set; } = new();

    /// <summary>Papers section.</summary>
    [SerializeOrder(9)]
    public StaffPapersWire Papers { get; set; } = new();

    /// <summary>Work section.</summary>
    [SerializeOrder(10)]
    public StaffWorkWire Work { get; set; } = new();

    /// <summary>Pay and insurance section.</summary>
    [SerializeOrder(11)]
    public StaffPayInsuranceWire PayInsurance { get; set; } = new();

    /// <summary>Leaving section.</summary>
    [SerializeOrder(12)]
    public StaffLeavingWire Leaving { get; set; } = new();

    /// <summary>Contracts and annexes.</summary>
    [SerializeOrder(13)]
    public StaffContractWire[] Contracts { get; set; } = [];

    /// <summary>Pay rows.</summary>
    [SerializeOrder(14)]
    public StaffPayWire[] Pay { get; set; } = [];

    /// <summary>Events.</summary>
    [SerializeOrder(15)]
    public StaffEventWire[] Events { get; set; } = [];

    /// <summary>Days off and overtime by year.</summary>
    [SerializeOrder(16)]
    public StaffYearWire[] Years { get; set; } = [];

    /// <summary>Required fields the record lacks, as on its list row.</summary>
    [SerializeOrder(17)]
    public StaffMissingFields Missing { get; set; }
}
