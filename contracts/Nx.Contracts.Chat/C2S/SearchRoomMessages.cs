// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Chat.C2S;

/// <summary>
/// Searches messages within a room using Vietnamese-aware full-text matching plus optional sender and time filters.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class SearchRoomMessages : PacketBase<SearchRoomMessages>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.SearchRoomMessages;

    /// <summary>Target room identifier.</summary>
    [SerializeOrder(0)]
    public Guid RoomId { get; set; }

    /// <summary>Search query string.</summary>
    [SerializeOrder(1)]
    public string Query { get; set; } = string.Empty;

    /// <summary>Optional sender filter, or <see cref="Guid.Empty"/> for any sender.</summary>
    [SerializeOrder(2)]
    public Guid SenderMemberId { get; set; }

    /// <summary>Optional inclusive start timestamp in UTC Unix milliseconds, or <c>0</c>.</summary>
    [SerializeOrder(3)]
    public long FromUnixMs { get; set; }

    /// <summary>Optional inclusive end timestamp in UTC Unix milliseconds, or <c>0</c>.</summary>
    [SerializeOrder(4)]
    public long ToUnixMs { get; set; }

    /// <summary>Maximum number of matching messages to return.</summary>
    [SerializeOrder(5)]
    public int Limit { get; set; } = 50;
}
