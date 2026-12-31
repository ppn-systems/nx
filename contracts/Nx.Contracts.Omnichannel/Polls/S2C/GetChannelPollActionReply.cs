// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.Polls.S2C;

/// <summary>Reply to <see cref="C2S.GetChannelPollAction"/>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetChannelPollActionReply : PacketBase<GetChannelPollActionReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.GetChannelPollActionReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>What was asked for.</summary>
    [SerializeOrder(1)]
    public ChannelPollActionKind Kind { get; set; }

    /// <summary>Where the act stands.</summary>
    [SerializeOrder(2)]
    public ChannelPollActionStatus ActionStatus { get; set; }
}
