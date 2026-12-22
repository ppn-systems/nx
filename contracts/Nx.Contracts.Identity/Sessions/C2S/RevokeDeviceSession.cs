// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.Sessions.C2S;

/// <summary>
/// Revokes a specific device session belonging to the caller or, for organization admins, another member in the same organization.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RevokeDeviceSession : PacketBase<RevokeDeviceSession>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.RevokeDeviceSession;

    /// <summary>Target member identifier, or <see cref="Guid.Empty"/> to target the caller's own session.</summary>
    [SerializeOrder(0)]
    public Guid TargetMemberId { get; set; }

    /// <summary>Identifier of the device session to revoke.</summary>
    [SerializeOrder(1)]
    public Guid TargetDeviceSessionId { get; set; }
}
