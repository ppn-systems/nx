// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Deals.C2S;

/// <summary>
/// Archives or restores a step. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ArchiveDealStage : PacketBase<ArchiveDealStage>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ArchiveDealStage;

    /// <summary>Step identifier.</summary>
    [SerializeOrder(0)]
    public Guid StageId { get; set; }

    /// <summary>Target archived flag.</summary>
    [SerializeOrder(1)]
    public bool Archived { get; set; }

    /// <summary>Step of the same pipeline that open deals of the archived step move to; <see cref="Guid.Empty"/> = none.</summary>
    [SerializeOrder(2)]
    public Guid MoveToStageId { get; set; }
}
