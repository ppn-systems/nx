// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.Units.C2S;

/// <summary>
/// Organization-admin request changing the assigned members of a unit: who to add and who to remove, never the wanted list,
/// so that a page loaded earlier does not undo what another administrator saved since. Adding who is in and removing who is
/// not changes nothing. The same member in both lists is invalid.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetOrganizationUnitMembers : PacketBase<SetOrganizationUnitMembers>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Most ids of one command, both lists together; must equal <c>OrganizationUnitRules.MaxAssignedMembers</c>.</summary>
    public const int MaxChangedMemberIds = 5000;

    /// <summary>Wire-level cap of <see cref="AddMemberIds"/>.</summary>
    public const int MaxAddMemberIds = MaxChangedMemberIds;

    /// <summary>Wire-level cap of <see cref="RemoveMemberIds"/>.</summary>
    public const int MaxRemoveMemberIds = MaxChangedMemberIds;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SetOrganizationUnitMembers;

    /// <summary>Unit identifier.</summary>
    [SerializeOrder(0)]
    public Guid UnitId { get; set; }

    /// <summary>Members to assign.</summary>
    [SerializeOrder(1)]
    public Guid[] AddMemberIds { get; set; } = [];

    /// <summary>Members to unassign.</summary>
    [SerializeOrder(2)]
    public Guid[] RemoveMemberIds { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (this.AddMemberIds is null || this.AddMemberIds.Length > MaxAddMemberIds)
        {
            failureReason = "AddMemberIds exceeds the per-command cap.";
            return false;
        }

        if (this.RemoveMemberIds is null || this.RemoveMemberIds.Length > MaxRemoveMemberIds)
        {
            failureReason = "RemoveMemberIds exceeds the per-command cap.";
            return false;
        }

        if (this.AddMemberIds.Length + this.RemoveMemberIds.Length > MaxChangedMemberIds)
        {
            failureReason = "AddMemberIds and RemoveMemberIds together exceed the per-command cap.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
