// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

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
