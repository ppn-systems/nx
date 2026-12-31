// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Messages;

namespace Nx.Contracts.Omnichannel.Polls.S2C;

/// <summary>Reply to <see cref="C2S.VoteChannelPoll"/>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class VoteChannelPollReply : PacketBase<VoteChannelPollReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.VoteChannelPollReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>The poll as stored now, when the status is <see cref="OpStatus.Stale"/>.</summary>
    [SerializeOrder(1)]
    public ChannelPollWire Poll { get; set; } = new();
}
