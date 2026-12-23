// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Administration.C2S;

/// <summary>
/// Requests one keyset page of the members of a channel, for administration.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListAdministeredRoomMembers : PacketBase<ListAdministeredRoomMembers>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.ListAdministeredRoomMembers;

    /// <summary>Target channel.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Exclusive keyset cursor; <see cref="Guid.Empty"/> requests the first page.</summary>
    [SerializeOrder(1)]
    public Guid AfterMemberId { get; set; }

    /// <summary>Page size (server clamps it).</summary>
    [SerializeOrder(2)]
    public int Limit { get; set; }
}
