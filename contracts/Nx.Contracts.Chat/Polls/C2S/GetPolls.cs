// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Chat.Polls.C2S;

/// <summary>
/// Reads the current state of polls the caller holds.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class GetPolls : PacketBase<GetPolls>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="MessageIds"/>.</summary>
    public const int MaxMessageIds = 50;

    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.GetPolls;

    /// <summary>Room of the polls.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Messages that carry polls.</summary>
    [SerializeOrder(1)]
    public Guid[] MessageIds { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.MessageIds, MaxMessageIds))
        {
            failureReason = "MessageIds exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
