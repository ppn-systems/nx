// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Identity.Sessions.S2C;

/// <summary>
/// Reply to <see cref="C2S.ListMemberDeviceSessions"/> carrying active device sessions.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListMemberDeviceSessionsReply : PacketBase<ListMemberDeviceSessionsReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.ListMemberDeviceSessionsReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Sessions, newest activity first.</summary>
    [SerializeOrder(1)]
    public DeviceSessionWire[] Sessions { get; set; } = [];
}
