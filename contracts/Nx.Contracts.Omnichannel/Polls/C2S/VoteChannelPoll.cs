// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Omnichannel.Polls.C2S;

/// <summary>Sets the whole choice of the connected account in a poll. Sent once, on one press.</summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class VoteChannelPoll : PacketBase<VoteChannelPoll>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Positions"/>: the most options a stored poll keeps.</summary>
    public const int MaxPositions = 50;

    /// <inheritdoc />
    public static ushort StaticOpCode => OmnichannelOpCode.VoteChannelPoll;

    /// <summary>Client-generated id of this request; the same id never asks twice.</summary>
    [SerializeOrder(0)]
    public Guid ClientRequestId { get; set; }

    /// <summary>Conversation of the poll.</summary>
    [SerializeOrder(1)]
    public Guid ConversationId { get; set; }

    /// <summary>Message of the poll.</summary>
    [SerializeOrder(2)]
    public Guid MessageId { get; set; }

    /// <summary>Version of the poll the agent saw.</summary>
    [SerializeOrder(3)]
    public int Version { get; set; }

    /// <summary>Positions of the chosen options; empty takes the choice back.</summary>
    [SerializeOrder(4)]
    public int[] Positions { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Positions, MaxPositions))
        {
            failureReason = "Positions exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
