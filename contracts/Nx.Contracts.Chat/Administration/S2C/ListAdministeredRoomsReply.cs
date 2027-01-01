// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Paging;

namespace Nx.Contracts.Chat.Administration.S2C;

/// <summary>
/// Server reply carrying a page of channels for administration.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListAdministeredRoomsReply : PacketBase<ListAdministeredRoomsReply>, IPacketStaticOpcode, IPagedReply
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.ListAdministeredRoomsReply;

    /// <summary>Operation status.</summary>
    [SerializeOrder(0)]
    public OpStatus Status { get; set; }

    /// <summary>Channels, ordered by name.</summary>
    [SerializeOrder(1)]
    public AdministeredRoomWire[] Rooms { get; set; } = [];

    /// <summary>Whether more channels follow.</summary>
    [SerializeOrder(2)]
    public bool HasMore { get; set; }

    /// <inheritdoc />
    [SerializeOrder(3)]
    public int Total { get; set; }

    /// <inheritdoc />
    [SerializeOrder(4)]
    public bool TotalIsMore { get; set; }
}
