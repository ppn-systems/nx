// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.C2S;

/// <summary>
/// Authenticated member request changing their own password.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ChangeOwnPassword : PacketBase<ChangeOwnPassword>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ChangeOwnPassword;

    /// <summary>Current password.</summary>
    [SerializeOrder(0)]
    public string CurrentPassword { get; set; } = string.Empty;

    /// <summary>New password.</summary>
    [SerializeOrder(1)]
    public string NewPassword { get; set; } = string.Empty;

    /// <summary>When true, revokes all other active device sessions for the caller.</summary>
    [SerializeOrder(2)]
    public bool RevokeOtherSessions { get; set; }
}
