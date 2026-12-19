// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.C2S;

/// <summary>Organization-admin request replacing the full assigned member set of a unit (idempotent replace-set).</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetOrgUnitMembers : PacketBase<SetOrgUnitMembers>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SetOrgUnitMembers;

    /// <summary>Unit identifier.</summary>
    [SerializeOrder(0)]
    public Guid UnitId { get; set; }

    /// <summary>Complete desired member identifiers (at most 5000).</summary>
    [SerializeOrder(1)]
    public Guid[] MemberIds { get; set; } = [];
}
