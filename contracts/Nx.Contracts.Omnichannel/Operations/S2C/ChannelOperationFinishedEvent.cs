// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Omnichannel.Operations.S2C;

/// <summary>Unsolicited server push notifying the requester that a channel operation finished.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ChannelOperationFinishedEvent : PacketBase<ChannelOperationFinishedEvent>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.ChannelOperationFinishedEvent;

    /// <summary>Identifier of the finished command.</summary>
    [SerializeOrder(0)]
    public Guid CommandId { get; set; }

    /// <summary>Channel account id for the operation, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(1)]
    public Guid ChannelAccountId { get; set; }

    /// <summary>Terminal operation state.</summary>
    [SerializeOrder(2)]
    public ChannelOperationState State { get; set; }

    /// <summary>Short summary code.</summary>
    [SerializeOrder(3)]
    public string SummaryCode { get; set; } = string.Empty;

    /// <summary>Primary text result.</summary>
    [SerializeOrder(4)]
    public string TextResult { get; set; } = string.Empty;

    /// <summary>Numeric result.</summary>
    [SerializeOrder(5)]
    public long NumberResult { get; set; }

    /// <summary>Channel account id returned by the operation (e.g. after password login), or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(6)]
    public Guid AccountId { get; set; }

    /// <summary>Failure reason code when <see cref="State"/> is <see cref="ChannelOperationState.Failed"/>.</summary>
    [SerializeOrder(7)]
    public string FailureReason { get; set; } = string.Empty;

    /// <summary>Result items returned by the operation.</summary>
    [SerializeOrder(8)]
    public ChannelOperationItemWire[] Items { get; set; } = [];
}
