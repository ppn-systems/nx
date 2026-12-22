// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.Units.C2S;

/// <summary>Organization-admin request replacing the full assigned member set of a unit (idempotent replace-set).</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetOrganizationUnitMembers : PacketBase<SetOrganizationUnitMembers>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level cap; must equal <c>OrganizationUnitRules.MaxAssignedMembers</c>.</summary>
    public const int MaxMemberIds = 5000;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SetOrganizationUnitMembers;

    /// <summary>Unit identifier.</summary>
    [SerializeOrder(0)]
    public Guid UnitId { get; set; }

    /// <summary>Complete desired member identifiers (at most 5000).</summary>
    [SerializeOrder(1)]
    public Guid[] MemberIds { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (this.MemberIds is null || this.MemberIds.Length > MaxMemberIds)
        {
            failureReason = "MemberIds exceeds the per-unit assignment cap.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
