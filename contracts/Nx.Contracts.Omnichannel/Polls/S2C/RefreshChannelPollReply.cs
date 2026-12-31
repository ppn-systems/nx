// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Messages;

namespace Nx.Contracts.Omnichannel.Polls.S2C;

/// <summary>Reply to <see cref="C2S.RefreshChannelPoll"/>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RefreshChannelPollReply : PacketBase<RefreshChannelPollReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.RefreshChannelPollReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Command of the read that is on its way; empty when this call started none.</summary>
    [SerializeOrder(1)]
    public Guid CommandId { get; set; }

    /// <summary>The poll as stored now.</summary>
    [SerializeOrder(2)]
    public ChannelPollWire Poll { get; set; } = new();
}
