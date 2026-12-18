// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Chat;

namespace Nx.Socket.Chat;

/// <summary>
/// Immutable client snapshot of a member inside a chat room.
/// </summary>
public sealed record RoomMemberSnapshot(
    Guid MemberId,
    string DisplayName,
    RoomMemberRole Role,
    Guid AvatarObjectId,
    long JoinedAtUnixMs);
