// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;

namespace Nx.Contracts.Omnichannel.Operations.S2C;

/// <summary>Reply to <see cref="C2S.RunChannelWorkspaceOperation"/>.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class RunChannelWorkspaceOperationReply : PacketBase<RunChannelWorkspaceOperationReply>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.RunChannelWorkspaceOperationReply;

    /// <summary>Operation outcome status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Queued connector command id.</summary>
    [SerializeOrder(1)]
    public Guid CommandId { get; set; }

    /// <summary>Current operation state.</summary>
    [SerializeOrder(2)]
    public ChannelOperationState State { get; set; }

    /// <summary>Short summary code when completed.</summary>
    [SerializeOrder(3)]
    public string SummaryCode { get; set; } = string.Empty;

    /// <summary>Primary text result when completed.</summary>
    [SerializeOrder(4)]
    public string TextResult { get; set; } = string.Empty;

    /// <summary>Numeric result when completed.</summary>
    [SerializeOrder(5)]
    public long NumberResult { get; set; }

    /// <summary>Channel account id returned by the operation, or <see cref="Guid.Empty"/>.</summary>
    [SerializeOrder(6)]
    public Guid AccountId { get; set; }

    /// <summary>Failure reason code when <see cref="State"/> is <see cref="ChannelOperationState.Failed"/>.</summary>
    [SerializeOrder(7)]
    public string FailureReason { get; set; } = string.Empty;

    /// <summary>Result items returned when completed.</summary>
    [SerializeOrder(8)]
    public ChannelOperationItemWire[] Items { get; set; } = [];
}
