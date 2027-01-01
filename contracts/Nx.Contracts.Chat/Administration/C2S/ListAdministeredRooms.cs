// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Diagnostics.CodeAnalysis;
using System;
using Nalix.Abstractions.Networking.Packets;
using Nalix.Abstractions.Serialization;
using Nalix.Codec.DataFrames;
using Nx.Contracts.Common.Paging;
using Nx.Contracts.Common.Wire;

namespace Nx.Contracts.Chat.Administration.C2S;

/// <summary>
/// Requests one page, by cursor or by number, of the organization's channels for administration. Direct rooms are never listed.
/// </summary>
[Packet]
[GenerateFormatter]
[SerializePackable(SerializeLayout.Explicit)]
public sealed partial class ListAdministeredRooms : PacketBase<ListAdministeredRooms>, IPacketStaticOpcode, IPacketValidatable, IPagedRequest
{
    /// <summary>Wire-level bound for <see cref="Query"/>.</summary>
    public const int MaxQuery = 128;

    /// <inheritdoc />
    public static ushort StaticOpCode => ChatOpCode.ListAdministeredRooms;

    /// <summary>Part of the channel name, matched without accents; empty for no name filter.</summary>
    [SerializeOrder(0)]
    public string Query { get; set; } = string.Empty;

    /// <summary>Channel kind to list.</summary>
    [SerializeOrder(1)]
    public AdministeredRoomKindFilter Kind { get; set; }

    /// <summary>Further conditions; a room must meet every one that is set.</summary>
    [SerializeOrder(2)]
    public AdministeredRoomFilter Filter { get; set; }

    /// <summary>Exclusive keyset cursor; <see cref="Guid.Empty"/> requests the first page.</summary>
    [SerializeOrder(3)]
    public Guid AfterRoomId { get; set; }

    /// <inheritdoc />
    [SerializeOrder(4)]
    public int Limit { get; set; }

    /// <inheritdoc />
    [SerializeOrder(5)]
    public int Page { get; set; }

    /// <summary>The order of numbered pages; by cursor only <see cref="AdministeredRoomSort.Name"/>.</summary>
    [SerializeOrder(6)]
    public AdministeredRoomSort Sort { get; set; }

    /// <summary>Largest first; by cursor only <see langword="false"/>.</summary>
    [SerializeOrder(7)]
    public bool Descending { get; set; }

    /// <inheritdoc />
    public bool Validate([NotNullWhen(false)] out string? failureReason)
    {
        if (!WireBounds.Within(this.Query, MaxQuery))
        {
            failureReason = "Query exceeds the wire bound.";
            return false;
        }

        failureReason = null;
        return true;
    }
}
