// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Identity.Units.C2S;

/// <summary>Organization-admin request creating (empty <see cref="UnitId"/>) or renaming an organization unit.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpsertOrganizationUnit : PacketBase<UpsertOrganizationUnit>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Name"/>; must equal ChatDomainPolicy.MaxRoomNameLength plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxName = 120 + WireBounds.TextSlack;

    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.UpsertOrganizationUnit;

    /// <summary>Unit to rename, or <see cref="Guid.Empty"/> to create.</summary>
    [SerializeOrder(0)]
    public Guid UnitId { get; set; }

    /// <summary>Unit kind on create; ignored on update.</summary>
    [SerializeOrder(1)]
    public OrganizationUnitKind Kind { get; set; } = OrganizationUnitKind.None;

    /// <summary>Unit display name.</summary>
    [SerializeOrder(2)]
    public string Name { get; set; } = string.Empty;

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Name, MaxName))
        {
            failureReason = "Name exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
