// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Deals.C2S;

/// <summary>
/// Archives or restores a pipeline.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ArchiveDealPipeline : PacketBase<ArchiveDealPipeline>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ArchiveDealPipeline;

    /// <summary>Pipeline identifier.</summary>
    [SerializeOrder(0)]
    public Guid PipelineId { get; set; }

    /// <summary>Target archived flag.</summary>
    [SerializeOrder(1)]
    public bool Archived { get; set; }

    /// <summary>Step of another pipeline that the open deals of the archived one move to; <see cref="Guid.Empty"/> = none.</summary>
    [SerializeOrder(2)]
    public Guid MoveToStageId { get; set; }
}
