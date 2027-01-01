// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Chat.Administration;
using Nx.Domain.Chat.Rooms;
using Nx.Domain.Common;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Persistence.Chat.Rooms;

/// <summary>One page of the channel list for administration.</summary>
/// <param name="NameQuery">Part of the name, matched without accents; empty for no name filter.</param>
/// <param name="Kind">Channel kind.</param>
/// <param name="Filter">Further conditions, all of which a room meets.</param>
/// <param name="AfterRoomId">Exclusive cursor; empty for the first page.</param>
/// <param name="Limit">Page size.</param>
/// <param name="InactiveBefore">A room with no member message since then counts as inactive.</param>
public sealed record AdministeredRoomQuery(
    string NameQuery,
    AdministeredRoomKindFilter Kind,
    AdministeredRoomFilter Filter,
    RoomId AfterRoomId,
    int Limit,
    DateTimeOffset InactiveBefore)
{
    /// <inheritdoc />
    public override string ToString() => $"{nameof(AdministeredRoomQuery)} {this.Filter}";

    /// <summary>Whether a page is asked by number: then <see cref="Offset"/>, <see cref="Sort"/> and the total count.</summary>
    public bool Numbered { get; init; }

    /// <summary>Rooms before a numbered page.</summary>
    public int Offset { get; init; }

    /// <summary>The order of a numbered page; ties by name and id.</summary>
    public AdministeredRoomSort Sort { get; init; }

    /// <summary>Largest first.</summary>
    public bool Descending { get; init; }

    /// <summary>How far the matching rooms of a numbered page are counted.</summary>
    public int CountCap { get; init; } = PageTotal.Cap;
}

/// <summary>Rooms of a page and, on a numbered one, how many match.</summary>
/// <param name="Rooms">Up to <c>Limit + 1</c> rooms.</param>
/// <param name="Total">The count.</param>
public sealed record AdministeredRoomPage(IReadOnlyList<AdministeredRoomRecord> Rooms, PageTotal Total);
