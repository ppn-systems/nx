// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.Sessions.C2S;

/// <summary>
/// Signs out the current device session or all active device sessions belonging to the authenticated member.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SignOutSession : PacketBase<SignOutSession>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SignOutSession;

    /// <summary>When <see langword="true"/>, revokes all active device sessions for the caller.</summary>
    [SerializeOrder(0)]
    public bool AllDevices { get; set; }
}
