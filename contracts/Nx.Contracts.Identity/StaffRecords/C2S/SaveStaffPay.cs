// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.StaffRecords.C2S;

/// <summary>Adds or corrects a pay row (replies with <c>MutationResult</c>).</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SaveStaffPay : PacketBase<SaveStaffPay>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="PayGrade"/>.</summary>
    public const int MaxPayGrade = 200 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SaveStaffPay;

    /// <summary>Record id.</summary>
    [SerializeOrder(0)]
    public Guid RecordId { get; set; }

    /// <summary>Version of the record the caller read.</summary>
    [SerializeOrder(1)]
    public long Version { get; set; }

    /// <summary>Row id, made by the client.</summary>
    [SerializeOrder(2)]
    public Guid RowId { get; set; }

    /// <summary>Effective date as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(3)]
    public int EffectiveDate { get; set; }

    /// <summary>Keep, set or clear the salary.</summary>
    [SerializeOrder(4)]
    public StaffValueAction SalaryAction { get; set; }

    /// <summary>Salary; only when set.</summary>
    [SerializeOrder(5)]
    public long Salary { get; set; }

    /// <summary>Pay grade.</summary>
    [SerializeOrder(6)]
    public string PayGrade { get; set; } = string.Empty;

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.PayGrade, MaxPayGrade))
        {
            failureReason = "PayGrade exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
