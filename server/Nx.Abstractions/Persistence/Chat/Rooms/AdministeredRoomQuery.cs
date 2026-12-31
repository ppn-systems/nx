// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Administration;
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
    DateTimeOffset InactiveBefore);
