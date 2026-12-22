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
/// Creates or updates a personal conversation label and its assigned room set.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class UpsertConversationLabel : PacketBase<UpsertConversationLabel>, IPacketStaticOpcode, IPacketValidatable
{
    /// <summary>Wire-level bound for <see cref="Name"/>; must equal ChatDomainPolicy.MaxLabelNameLength plus <c>WireBounds.TextSlack</c> (the service trims before checking).</summary>
    public const int MaxName = 40 + WireBounds.TextSlack;

    /// <summary>Wire-level bound for <see cref="RoomIds"/>; must equal ChatDomainPolicy.MaxRoomsPerLabel.</summary>
    public const int MaxRoomIds = 1000;

    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.UpsertConversationLabel;

    /// <summary>Label identifier, or <see cref="Guid.Empty"/> to create a new label.</summary>
    [SerializeOrder(0)]
    public Guid LabelId { get; set; }

    /// <summary>Label display name.</summary>
    [SerializeOrder(1)]
    public string Name { get; set; } = string.Empty;

    /// <summary>Palette color index (<c>0..7</c>).</summary>
    [SerializeOrder(2)]
    public byte ColorIndex { get; set; }

    /// <summary>Display sort order.</summary>
    [SerializeOrder(3)]
    public int SortOrder { get; set; }

    /// <summary>Room identifiers assigned to this label.</summary>
    [SerializeOrder(4)]
    public Guid[] RoomIds { get; set; } = [];

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Name, MaxName))
        {
            failureReason = "Name exceeds the wire bound.";
            return false;
        }

        if (!WireBounds.Within(this.RoomIds, MaxRoomIds))
        {
            failureReason = "RoomIds exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
