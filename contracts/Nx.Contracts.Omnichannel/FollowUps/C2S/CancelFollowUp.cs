// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.FollowUps.C2S;

/// <summary>
/// Cancels an open follow-up. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class CancelFollowUp : PacketBase<CancelFollowUp>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.CancelFollowUp;

    /// <summary>Follow-up to cancel.</summary>
    [SerializeOrder(0)]
    public Guid FollowUpId { get; set; }

    /// <summary>Version the caller read.</summary>
    [SerializeOrder(1)]
    public int Version { get; set; }
}
