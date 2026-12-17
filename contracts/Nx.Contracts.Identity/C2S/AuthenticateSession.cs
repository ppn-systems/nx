// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.C2S;

/// <summary>
/// Authenticates an existing device session token after <c>WireHello</c> succeeds and triggers token rotation.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class AuthenticateSession : PacketBase<AuthenticateSession>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.AuthenticateSession;

    /// <summary>Current opaque device session token (<c>nxs_...</c>).</summary>
    [SerializeOrder(0)]
    public string SessionToken { get; set; } = string.Empty;

    /// <summary>Client device identifier bound to the session.</summary>
    [SerializeOrder(1)]
    public Guid DeviceId { get; set; }
}
