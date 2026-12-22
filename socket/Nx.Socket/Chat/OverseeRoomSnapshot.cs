// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Chat.Rooms;

namespace Nx.Socket.Chat;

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
    bool IsArchived);
