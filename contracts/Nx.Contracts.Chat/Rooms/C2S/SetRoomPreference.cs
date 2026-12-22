// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.Rooms.C2S;

/// <summary>
/// Updates the caller's personal pin, mute, and hide state for a conversation.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SetRoomPreference : PacketBase<SetRoomPreference>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SetRoomPreference;

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Whether the conversation is pinned to the top of the caller's list.</summary>
    [SerializeOrder(1)]
    public bool IsPinned { get; set; }

    /// <summary>Mute expiry in UTC Unix milliseconds, <c>-1</c> for indefinitely, or <c>0</c> for unmuted.</summary>
    [SerializeOrder(2)]
    public long MutedUntilUnixMs { get; set; }

    /// <summary>Whether the conversation is hidden from the default sidebar.</summary>
    [SerializeOrder(3)]
    public bool IsHidden { get; set; }
}
