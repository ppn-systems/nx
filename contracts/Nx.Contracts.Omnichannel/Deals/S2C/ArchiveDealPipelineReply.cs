// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.Deals.S2C;

/// <summary>
/// Reply to <see cref="C2S.ArchiveDealPipeline"/>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ArchiveDealPipelineReply : PacketBase<ArchiveDealPipelineReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ArchiveDealPipelineReply;

    /// <summary>Operation outcome status; <c>Conflict</c> = a step to move the open deals to is needed, or the name is taken.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }
}
