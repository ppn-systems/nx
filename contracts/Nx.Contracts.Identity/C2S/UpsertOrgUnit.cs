// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.C2S;

/// <summary>Organization-admin request creating (empty <see cref="UnitId"/>) or renaming an organization unit.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpsertOrgUnit : PacketBase<UpsertOrgUnit>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.UpsertOrgUnit;

    /// <summary>Unit to rename, or <see cref="Guid.Empty"/> to create.</summary>
    [SerializeOrder(0)]
    public Guid UnitId { get; set; }

    /// <summary>Unit kind on create; ignored on update.</summary>
    [SerializeOrder(1)]
    public OrgUnitKind Kind { get; set; } = OrgUnitKind.None;

    /// <summary>Unit display name.</summary>
    [SerializeOrder(2)]
    public string Name { get; set; } = string.Empty;
}
