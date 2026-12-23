// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Administration.C2S;

/// <summary>
/// Closes a channel (nobody can post, members keep reading) or opens it again. Replies with <c>MutationResult</c>.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetRoomClosed : PacketBase<SetRoomClosed>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SetRoomClosed;

    /// <summary>Target channel.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Whether the channel is closed from now on.</summary>
    [SerializeOrder(1)]
    public bool IsClosed { get; set; }
}
