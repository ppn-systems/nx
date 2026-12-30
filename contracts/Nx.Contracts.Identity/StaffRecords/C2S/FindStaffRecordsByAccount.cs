// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.StaffRecords.C2S;

/// <summary>Asks which of the named accounts have a staff record.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class FindStaffRecordsByAccount : PacketBase<FindStaffRecordsByAccount>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="AccountMemberIds"/>; must equal StaffRecordPolicy.MaxAccountLookup.</summary>
    public const int MaxAccountMemberIds = 100;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.FindStaffRecordsByAccount;

    /// <summary>Accounts asked about.</summary>
    [SerializeOrder(0)]
    public Guid[] AccountMemberIds { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.AccountMemberIds, MaxAccountMemberIds))
        {
            failureReason = "AccountMemberIds exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
