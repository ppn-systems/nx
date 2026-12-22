// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.Sessions.S2C;

/// <summary>
/// Unsolicited server push informing a live connection that its device session was revoked before disconnect.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SessionRevokedEvent : PacketBase<SessionRevokedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.SessionRevokedEvent;

    /// <summary>Revoked device session identifier.</summary>
    [SerializeOrder(0)]
    public Guid DeviceSessionId { get; set; }

    /// <summary>Reason the session was revoked.</summary>
    [SerializeOrder(1)]
    public SessionRevokeReason Reason { get; set; }
}
