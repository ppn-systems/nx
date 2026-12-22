// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Chat.Labels.C2S;

/// <summary>
/// Replaces the set of personal conversation labels assigned to a room for the authenticated member.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetRoomConversationLabels : PacketBase<SetRoomConversationLabels>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="LabelIds"/>; must equal ChatDomainPolicy.MaxLabelsPerMember.</summary>
    public const int MaxLabelIds = 32;

    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SetRoomConversationLabels;

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Label identifiers to assign to the room.</summary>
    [SerializeOrder(1)]
    public Guid[] LabelIds { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.LabelIds, MaxLabelIds))
        {
            failureReason = "LabelIds exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
