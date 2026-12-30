// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.StaffRecords.C2S;

/// <summary>Saves the papers section (replies with <c>MutationResult</c>).</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SaveStaffPapers : PacketBase<SaveStaffPapers>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="IdNumber"/>.</summary>
    public const int MaxIdNumber = 32 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="IssuePlace"/>.</summary>
    public const int MaxIssuePlace = 200 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SaveStaffPapers;

    /// <summary>Record id.</summary>
    [SerializeOrder(0)]
    public Guid RecordId { get; set; }

    /// <summary>Version of the record the caller read.</summary>
    [SerializeOrder(1)]
    public long Version { get; set; }

    /// <summary>Kind of paper.</summary>
    [SerializeOrder(2)]
    public StaffPaperKind Kind { get; set; }

    /// <summary>Keep, set or clear the number.</summary>
    [SerializeOrder(3)]
    public StaffValueAction IdNumberAction { get; set; }

    /// <summary>Number; only when set.</summary>
    [SerializeOrder(4)]
    public string IdNumber { get; set; } = string.Empty;

    /// <summary>Issue date as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(5)]
    public int IssueDate { get; set; }

    /// <summary>Issue place.</summary>
    [SerializeOrder(6)]
    public string IssuePlace { get; set; } = string.Empty;

    /// <summary>Expiry as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(7)]
    public int Expiry { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.IdNumber, MaxIdNumber))
        {
            failureReason = "IdNumber exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.IssuePlace, MaxIssuePlace))
        {
            failureReason = "IssuePlace exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
