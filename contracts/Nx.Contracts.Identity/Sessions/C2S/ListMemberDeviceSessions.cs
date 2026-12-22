// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.Sessions.C2S;

/// <summary>
/// Requests the active device sessions of a member (<see cref="Guid.Empty"/> = the caller).
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListMemberDeviceSessions : PacketBase<ListMemberDeviceSessions>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ListMemberDeviceSessions;

    /// <summary>Target member identifier, or <see cref="Guid.Empty"/> for the caller.</summary>
    [SerializeOrder(0)]
    public Guid TargetMemberId { get; set; }
}
