// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Contracts.Chat.Rooms;

namespace Nx.Socket.Chat.Rooms;

/// <summary>
/// Immutable client snapshot of a group room shared with a peer member.
/// </summary>
public sealed record MutualGroupSnapshot(
    Guid RoomId,
    RoomKind Kind,
    string Name,
    Guid AvatarObjectId,
    int MemberCount);
