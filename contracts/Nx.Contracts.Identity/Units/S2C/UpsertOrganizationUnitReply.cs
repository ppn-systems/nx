// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.Units.S2C;

/// <summary>Reply to <see cref="C2S.UpsertOrganizationUnit"/>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpsertOrganizationUnitReply : PacketBase<UpsertOrganizationUnitReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.UpsertOrganizationUnitReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Created or updated unit identifier.</summary>
    [SerializeOrder(1)]
    public Guid UnitId { get; set; }

    /// <summary>Managed room identifier.</summary>
    [SerializeOrder(2)]
    public Guid RoomId { get; set; }
}
