// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Polls.S2C;

/// <summary>Unsolicited server push, sent only to the requester, reporting how a poll act ended.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ChannelPollActionFinishedEvent : PacketBase<ChannelPollActionFinishedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ChannelPollActionFinishedEvent;

    /// <summary>Id of the request.</summary>
    [SerializeOrder(0)]
    public Guid ClientRequestId { get; set; }

    /// <summary>What was asked for.</summary>
    [SerializeOrder(1)]
    public ChannelPollActionKind Kind { get; set; }

    /// <summary>How it ended.</summary>
    [SerializeOrder(2)]
    public ChannelPollActionStatus Outcome { get; set; }
}
