// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Tags.C2S;

/// <summary>
/// Archives or restores a tag. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ArchiveTag : PacketBase<ArchiveTag>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ArchiveTag;

    /// <summary>Tag identifier.</summary>
    [SerializeOrder(0)]
    public Guid TagId { get; set; }

    /// <summary>Target archived flag.</summary>
    [SerializeOrder(1)]
    public bool Archived { get; set; }
}
