// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.StaffRecords.C2S;

/// <summary>Saves the work section (replies with <c>MutationResult</c>).</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SaveStaffWork : PacketBase<SaveStaffWork>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="EmployeeCode"/>.</summary>
    public const int MaxEmployeeCode = 32 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Position"/>.</summary>
    public const int MaxPosition = 200 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Department"/>.</summary>
    public const int MaxDepartment = 200 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="Qualification"/>.</summary>
    public const int MaxQualification = 200 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="SkillGrade"/>.</summary>
    public const int MaxSkillGrade = 200 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SaveStaffWork;

    /// <summary>Record id.</summary>
    [SerializeOrder(0)]
    public Guid RecordId { get; set; }

    /// <summary>Version of the record the caller read.</summary>
    [SerializeOrder(1)]
    public long Version { get; set; }

    /// <summary>Employee code; unique in the organization when given.</summary>
    [SerializeOrder(2)]
    public string EmployeeCode { get; set; } = string.Empty;

    /// <summary>Position.</summary>
    [SerializeOrder(3)]
    public string Position { get; set; } = string.Empty;

    /// <summary>Department.</summary>
    [SerializeOrder(4)]
    public string Department { get; set; } = string.Empty;

    /// <summary>Start date as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(5)]
    public int StartDate { get; set; }

    /// <summary>Qualification.</summary>
    [SerializeOrder(6)]
    public string Qualification { get; set; } = string.Empty;

    /// <summary>Skill grade.</summary>
    [SerializeOrder(7)]
    public string SkillGrade { get; set; } = string.Empty;

    /// <summary>Record of the direct manager, or empty.</summary>
    [SerializeOrder(8)]
    public Guid ManagerRecordId { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.EmployeeCode, MaxEmployeeCode))
        {
            failureReason = "EmployeeCode exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.Position, MaxPosition))
        {
            failureReason = "Position exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.Department, MaxDepartment))
        {
            failureReason = "Department exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.Qualification, MaxQualification))
        {
            failureReason = "Qualification exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.SkillGrade, MaxSkillGrade))
        {
            failureReason = "SkillGrade exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
