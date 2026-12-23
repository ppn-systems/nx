// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using Nx.Contracts.Chat.Rooms;

namespace Nx.Socket.Chat;

/// <summary>One channel as room administration sees it: never a message, a topic or an unread count.</summary>
public sealed record AdministeredRoomSnapshot(
    Guid RoomId,
    RoomKind Kind,
    string Name,
    int MemberCount,
    int OwnerCount,
    IReadOnlyList<string> OwnerNames,
    long LastActivityDayUnixMs,
    long CreatedAtUnixMs,
    bool IsClosed,
    bool IsManaged,
    bool HasLegalHold,
    bool IsCallerMember);
