// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Proxies.C2S;

/// <summary>
/// Queues a check of an egress proxy. Replies with <c>MutationResult</c>; the outcome is stored on the proxy.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CheckEgressProxy : PacketBase<CheckEgressProxy>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.CheckEgressProxy;

    /// <summary>Proxy to check.</summary>
    [SerializeOrder(0)]
    public Guid ProxyId { get; set; }
}
