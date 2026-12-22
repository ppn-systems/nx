// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.QuickReplies.S2C;

/// <summary>
/// Unsolicited server push hinting that quick replies changed; the client refetches.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class QuickRepliesChangedEvent : PacketBase<QuickRepliesChangedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.QuickRepliesChangedEvent;

    /// <summary>Affected scope.</summary>
    [SerializeOrder(0)]
    public QuickReplyScope Scope { get; set; }
}
