// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;

namespace Nx.Contracts.Storage.C2S;

/// <summary>
/// Requests one page of the files the organization keeps.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListLibraryFiles : PacketBase<ListLibraryFiles>, IPacketStaticOpcode
{
    /// <inheritdoc />
    public static ushort StaticOpCode => StorageOpCode.ListLibraryFiles;

    /// <summary>Order of the list.</summary>
    [SerializeOrder(0)]
    public LibrarySort Sort { get; set; }

    /// <summary>Kind of place, or any.</summary>
    [SerializeOrder(1)]
    public LibraryPlace Place { get; set; }

    /// <summary>Kind of file, or any.</summary>
    [SerializeOrder(2)]
    public LibraryFileKind Kind { get; set; }

    /// <summary>Only files this member sent; empty for every sender.</summary>
    [SerializeOrder(3)]
    public Guid SenderMemberId { get; set; }

    /// <summary>Only this room; empty for every room.</summary>
    [SerializeOrder(4)]
    public Guid RoomId { get; set; }

    /// <summary>Stored at or after; 0 for no bound.</summary>
    [SerializeOrder(5)]
    public long FromUnixMs { get; set; }

    /// <summary>Stored before; 0 for no bound.</summary>
    [SerializeOrder(6)]
    public long ToUnixMs { get; set; }

    /// <summary>At least this many bytes; 0 for no bound.</summary>
    [SerializeOrder(7)]
    public long MinSizeBytes { get; set; }

    /// <summary>The last file of the page before; empty for the first page.</summary>
    [SerializeOrder(8)]
    public Guid AfterObjectId { get; set; }

    /// <summary>Its size, when the list is ordered by size.</summary>
    [SerializeOrder(9)]
    public long AfterSizeBytes { get; set; }

    /// <summary>Rows asked for; 0 for the usual page.</summary>
    [SerializeOrder(10)]
    public int Limit { get; set; }

    /// <summary>Only this customer conversation; empty for every one. Not with a room, a member or a contact.</summary>
    [SerializeOrder(11)]
    public Guid ConversationId { get; set; }

    /// <summary>
    /// Only what this contact sent in direct conversations; empty for everybody. Not with a room, a member or a
    /// conversation.
    /// </summary>
    [SerializeOrder(12)]
    public Guid SenderContactId { get; set; }
}
