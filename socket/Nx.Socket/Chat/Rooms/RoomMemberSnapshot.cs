// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;

namespace Nx.Socket.Chat.Rooms;

/// <summary>
/// Immutable client snapshot of a member inside a chat room.
/// </summary>
public sealed record RoomMemberSnapshot(
    Guid MemberId,
    string DisplayName,
    RoomMemberRole Role,
    Guid AvatarObjectId);
