// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Proxies.C2S;

/// <summary>
/// Assigns an egress proxy to a channel account, or removes the assignment. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetChannelAccountProxy : PacketBase<SetChannelAccountProxy>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.SetChannelAccountProxy;

    /// <summary>Channel account.</summary>
    [SerializeOrder(0)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>Proxy to assign, or <see cref="Guid.Empty"/> to remove the assignment.</summary>
    [SerializeOrder(1)]
    public Guid ProxyId { get; set; }
}
