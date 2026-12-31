// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Storage.C2S;

/// <summary>
/// Requests one page of the pictures members sent.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListPictures : PacketBase<ListPictures>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.ListPictures;

    /// <summary>Order of the list.</summary>
    [SerializeOrder(0)]
    public PictureSort Sort { get; set; }

    /// <summary>Kind of room, or any.</summary>
    [SerializeOrder(1)]
    public PicturePlace Place { get; set; }

    /// <summary>Only this sender; empty for every sender.</summary>
    [SerializeOrder(2)]
    public Guid SenderId { get; set; }

    /// <summary>Only this room; empty for every room.</summary>
    [SerializeOrder(3)]
    public Guid RoomId { get; set; }

    /// <summary>Sent at or after; 0 for no bound.</summary>
    [SerializeOrder(4)]
    public long FromUnixMs { get; set; }

    /// <summary>Sent before; 0 for no bound.</summary>
    [SerializeOrder(5)]
    public long ToUnixMs { get; set; }

    /// <summary>At least this many bytes; 0 for no bound.</summary>
    [SerializeOrder(6)]
    public long MinSizeBytes { get; set; }

    /// <summary>The last message of the page before; empty for the first page.</summary>
    [SerializeOrder(7)]
    public Guid AfterMessageId { get; set; }

    /// <summary>Its size, when the list is ordered by size.</summary>
    [SerializeOrder(8)]
    public long AfterSizeBytes { get; set; }

    /// <summary>Rows asked for; 0 for the usual page.</summary>
    [SerializeOrder(9)]
    public int Limit { get; set; }
}
