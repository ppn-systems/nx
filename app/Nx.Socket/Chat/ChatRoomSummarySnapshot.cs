// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using Nx.Contracts.Chat;

namespace Nx.Socket.Chat;

/// <summary>
/// Immutable client-side snapshot of a chat room summary from <c>SyncRooms</c>.
/// </summary>
public sealed record ChatRoomSummarySnapshot(
    Guid RoomId,
    RoomKindWire Kind,
    string Name,
    string Topic,
    Guid PeerMemberId,
    long LastSeq,
    int MetadataVersion,
    int MemberCount,
    RoomMemberRoleWire MyRole,
    long LastReadSeq,
    int MentionCount,
    int UnreadCountCapped,
    int AllMentionCountCapped);
