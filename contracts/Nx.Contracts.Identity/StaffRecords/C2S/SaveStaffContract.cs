// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.StaffRecords.C2S;

/// <summary>Adds or corrects a contract or an annex (replies with <c>MutationResult</c>).</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SaveStaffContract : PacketBase<SaveStaffContract>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Number"/>.</summary>
    public const int MaxNumber = 32 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SaveStaffContract;

    /// <summary>Record id.</summary>
    [SerializeOrder(0)]
    public Guid RecordId { get; set; }

    /// <summary>Version of the record the caller read.</summary>
    [SerializeOrder(1)]
    public long Version { get; set; }

    /// <summary>Row id, made by the client.</summary>
    [SerializeOrder(2)]
    public Guid RowId { get; set; }

    /// <summary>The contract of an annex; empty for a contract.</summary>
    [SerializeOrder(3)]
    public Guid ContractRowId { get; set; }

    /// <summary>Type; not given for an annex.</summary>
    [SerializeOrder(4)]
    public StaffContractType Type { get; set; }

    /// <summary>Number.</summary>
    [SerializeOrder(5)]
    public string Number { get; set; } = string.Empty;

    /// <summary>Signing date as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(6)]
    public int SigningDate { get; set; }

    /// <summary>Expiry as <c>yyyymmdd</c>; <c>0</c> for none.</summary>
    [SerializeOrder(7)]
    public int Expiry { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Number, MaxNumber))
        {
            failureReason = "Number exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
