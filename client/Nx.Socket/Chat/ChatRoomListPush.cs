// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Chat.Rooms;

namespace Nx.Socket.Chat;

/// <summary>
/// Immutable client-side push notification for a room-list or read-state change.
/// </summary>
public sealed record ChatRoomListPush(
    Guid RoomId,
    RoomListChangeKind ChangeKind,
    long LastReadSeq,
    int MentionCount,
    int MetadataVersion);
