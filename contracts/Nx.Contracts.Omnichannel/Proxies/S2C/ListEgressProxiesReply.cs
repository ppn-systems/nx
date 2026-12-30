// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.Proxies.S2C;

/// <summary>
/// Reply to <see cref="C2S.ListEgressProxies"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListEgressProxiesReply : PacketBase<ListEgressProxiesReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ListEgressProxiesReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Proxies of the organization.</summary>
    [SerializeOrder(1)]
    public EgressProxyWire[] Proxies { get; set; } = [];

    /// <summary>Whether the server can store proxy credentials.</summary>
    [SerializeOrder(2)]
    public bool CanStoreCredentials { get; set; }

    /// <summary>Two letters of the country the server stands in, empty when unknown.</summary>
    [SerializeOrder(3)]
    public string ServerCountry { get; set; } = string.Empty;
}
