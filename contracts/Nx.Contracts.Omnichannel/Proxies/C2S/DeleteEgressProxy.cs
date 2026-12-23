// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Proxies.C2S;

/// <summary>
/// Deletes an egress proxy no account uses. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class DeleteEgressProxy : PacketBase<DeleteEgressProxy>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.DeleteEgressProxy;

    /// <summary>Proxy to delete.</summary>
    [SerializeOrder(0)]
    public Guid ProxyId { get; set; }
}
