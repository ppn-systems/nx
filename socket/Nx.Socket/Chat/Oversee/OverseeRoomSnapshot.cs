// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;

namespace Nx.Socket.Chat.Oversee;

/// <summary>
/// Immutable client-side snapshot of a channel listed in read-only oversee mode.
/// </summary>
public sealed record OverseeRoomSnapshot(
    Guid RoomId,
    RoomKind Kind,
    string Name,
    string Topic,
    long LastSeq,
    int MemberCount,
    bool IsDeleted);
