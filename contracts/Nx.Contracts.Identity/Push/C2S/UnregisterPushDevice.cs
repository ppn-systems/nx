// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Identity.Push.C2S;

/// <summary>
/// Authenticated request unregistering a push device previously registered by the caller.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UnregisterPushDevice : PacketBase<UnregisterPushDevice>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => IdentityOpCode.UnregisterPushDevice;

    /// <summary>Push registration identifier returned by <c>RegisterPushDeviceReply</c>.</summary>
    [SerializeOrder(0)]
    public Guid PushDeviceId { get; set; }
}
