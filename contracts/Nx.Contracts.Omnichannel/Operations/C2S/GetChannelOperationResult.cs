// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Operations.C2S;

/// <summary>Queries the current status or result of a queued channel operation.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetChannelOperationResult : PacketBase<GetChannelOperationResult>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.GetChannelOperationResult;

    /// <summary>Identifier of the queued command.</summary>
    [SerializeOrder(0)]
    public Guid CommandId { get; set; }
}
